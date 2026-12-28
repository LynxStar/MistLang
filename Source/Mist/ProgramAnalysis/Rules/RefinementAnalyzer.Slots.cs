using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private static void NeedTuple(AnalysisContext context, TupleChoices choices)
    {
        if(TupleEntry.Of(choices, context.Refinements.Proves) is { Constituent: null, Refused: var refused })
        {
            RefinementFindings.ReportUnreadable(context, choices.Value, refused, DiagnosticSnapshot.Type(choices.Target), choices.Value, onConstraint: null);
        }
    }

    private sealed partial class Proving
    {
        private readonly Dictionary<Expression, FactState> evaluated = new(ReferenceEqualityComparer.Instance);

        private readonly HashSet<Expression> refused = new(ReferenceEqualityComparer.Instance);

        private void NeedClosing(FactState state, Expression value, IMistType target, SlotMeeting? meeting)
        {
            if(value.Type is not ErrorType && SlotIdentity.Judge(state, value, target, factReading, budget, Met(meeting)) is { } unproven)
            {
                ReportClosing(unproven, value.Node, [value]);
            }
        }

        private void NeedClosing(FactState state, IMistType source, IMistType target, SyntaxNode at, IReadOnlyList<Expression> about, SlotMeeting? meeting = null)
        {
            if(source is not ErrorType && SlotIdentity.Judge(state, source, target, through: null, factReading, budget, Met(meeting)) is { } unproven)
            {
                ReportClosing(unproven, at, about);
            }
        }

        // C# converts a stored tuple's element by its type alone, so a proof of another constituent does not place it there.
        private void NeedStored(FactState state, Expression element, UnionType slot, Expression at)
        {
            NeedRefinement(state, element, slot, at, onConstraint: null, measured: null, Reading.None, PlainEntry.Conversion, stored: true);
        }

        private static bool OwesRefinement(ElementRead read)
        {
            return read is { Source: not TupleLiteralExpression, Element: not ErrorType } && (Refined(read.Variable.Type) || TupleEntry.HoldsRefinedSlot(read.Variable.Type)) && !ReferenceEquals(read.Element, read.Variable.Type)
                && !PlainConstituent.Takes(read.Variable.Type, read.Value, PlainEntry.Conversion);
        }

        private SlotMeeting Met(SlotMeeting? meeting)
        {
            return (meeting ?? SlotMeeting.Fit) with { Values = sites.Values, Evaluated = evaluated, Refused = refused, WrittenRefusals = written?.Refusals };
        }

        private void ReportClosing(UnprovenSlot unproven, SyntaxNode at, IReadOnlyList<Expression> about)
        {
            refused.UnionWith(about);

            switch(unproven.Kind)
            {
                case UnprovenKind.Ambiguous:
                    context.Report(
                        ProgramModelDiagnostics.AbstractClosingAmbiguous, at, about, DiagnosticSnapshot.Type(unproven.Source), DiagnosticSnapshot.Type(unproven.Target),
                        new SequenceValue(SlotKind.Type, [.. unproven.Closings.Select(closing => (SlotValue)DiagnosticSnapshot.Type(closing))], ItemPrefix: "'", ItemSuffix: "'"));
                    return;

                case UnprovenKind.NeedsExactClass:
                    context.Report(ProgramModelDiagnostics.AbstractClosingNeedsExactClass, at, about, DiagnosticSnapshot.Type(unproven.Source), DiagnosticSnapshot.Type(unproven.Target));
                    return;

                case UnprovenKind.Widens:
                    context.Report(
                        ProgramAnalysisDiagnostics.AbstractValueWidens, at, about, DiagnosticSnapshot.Type(unproven.Source), DiagnosticSnapshot.Type(unproven.Target),
                        new NameValue(unproven.Suggestion ?? ""));
                    return;
            }

            var (source, target) = (DiagnosticSnapshot.Type(unproven.Source), DiagnosticSnapshot.Type(unproven.Target));

            if(unproven.Refinement is { } refinement)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ClosingRefinementNotProven, at, about, source, target, new NameValue(unproven.Left), new NameValue(refinement), RefinementFindings.Case(unproven.Proof));
                return;
            }

            context.Report(
                ProgramAnalysisDiagnostics.ClosingNotProven, at, about,
                source with { Spelling = unproven.SourceSpelling ?? source.Spelling }, target with { Spelling = unproven.TargetSpelling ?? target.Spelling }, new NameValue(unproven.Left), new NameValue(unproven.Right), RefinementFindings.Case(unproven.Proof),
                Held(unproven, about, unproven.Holding?.Returned == true ? target : source));
        }

        private OptionalValue Held(UnprovenSlot unproven, IReadOnlyList<Expression> about, TypeValue written)
        {
            if(unproven.Holding is not { } holding || sites.CallOf(holding.Own) is not { } call || about is not [var value]
                || !(holding.Returned ? ReferenceEquals(SlotReads.Written(value), call) : call.Arguments.Any(argument => ReferenceEquals(argument, value))))
            {
                return NestedHolding.Absent;
            }

            var (site, taker) = holding.Returned ? NestedHolding.Site(context, value) : (HeldAt.Elsewhere, null);
            return holding.Explain(call, written.Spelling, site, taker);
        }

        private static ElementRead? Iterated(ForEachStatement loop)
        {
            return EnumerableElement.OfLoop(loop.Collection.Type) is { } element ? new ElementRead(loop.Collection, element, loop.ElementConversion, loop.Variable) : null;
        }

        private static IEnumerable<ElementRead> Deconstructed(TupleDeconstructionStatement deconstruction)
        {
            var elements = deconstruction.Initializer.Type switch
            {
                INamedTupleType named => named.Underlying.ElementTypes,
                ITupleType tuple => tuple.ElementTypes,
                _ => null,
            };

            return elements is null || elements.Count != deconstruction.Targets.Count
                ? []
                : elements.Select((element, i) => new ElementRead(deconstruction.Initializer, element, deconstruction.ElementConversions[i], deconstruction.Targets[i]));
        }

        // A tuple literal's elements are values of their own, proven where each is evaluated (TupleRefinementSites).
        private sealed record ElementRead(
            Expression Source, IMistType Element, ImplicitConversionExpression? Conversion, LocalVariable Variable)
        {
            public Expression Value { get; } = (Expression?)Conversion ?? new ElementReadExpression(Source.Node, Element);
        }
    }
}
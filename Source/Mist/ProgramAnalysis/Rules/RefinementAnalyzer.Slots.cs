using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        private readonly Dictionary<Expression, FactState> evaluated = new(ReferenceEqualityComparer.Instance);

        private readonly HashSet<Expression> refused = new(ReferenceEqualityComparer.Instance);

        private HashSet<Expression>? parts;

        public void Judge(FlowGraph graph, FactState entry, ILookup<Expression, IMistType> tupleSites, IReadOnlyList<Parameter>? parameters = null)
        {
            var needsReplay = written?.HasSitesInOrBelow(graph) == true || NeedsFacts(graph, tupleSites);
            NestedEntries? nestedEntries = null;
            if(needsReplay)
            {
                var flow = new FactFlow(holders, lifted, effects, graph, alternativeCap);
                var solution = flow.Solve(graph, entry, parameters ?? []);

                // A hoisted call can need the verdict of a signature written later in this graph.
                written?.JudgeIn(graph, solution);
                nestedEntries = graph.Nested.Count == 0 ? null : new NestedEntries(graph, flow, written);
                var replacements = new Lazy<ReplacementFacts>(() => new ReplacementFacts(graph, flow, solution));
                solution.Replay((state, step) =>
                {
                    nestedEntries?.Record(state, step);
                    Replayed(graph, flow, state, step, replacements);
                }, (state, step) =>
                {
                    if(step is { Kind: FlowStepKind.Evaluate, Node: Expression value } && SlotReads.HasTupleSlots(value.Type))
                    {
                        // Later arguments can write through the tuple's original storage before the call is checked.
                        evaluated[value] = state;
                    }

                    JudgeTupleElement(state, step, tupleSites);
                    JudgeOwedRefinement(state, step);
                });
                nestedEntries?.RecordUncalled(solution);
            }

            foreach(var (node, nested) in graph.Nested)
            {
                var entryFacts = nestedEntries?.At(node);
                if(!needsReplay || node is LocalFunctionStatement || entryFacts is not null)
                {
                    JudgeNested(node, nested, entryFacts ?? FactFlow.Nothing, tupleSites);
                }
            }
        }

        private void JudgeNested(object node, FlowGraph graph, FactState entry, ILookup<Expression, IMistType> tupleSites)
        {
            var function = (node as LocalFunctionStatement)?.Function;
            new Proving(context, lifted, effects, holders, matchLimit, budget, alternativeCap, sites, written, SlotIdentity.ReturnSite(function))
                .Judge(graph, entry, tupleSites, function?.ParametersList);
        }

        private void Replayed(FlowGraph graph, FactFlow flow, FactState state, FlowStep step, Lazy<ReplacementFacts> replacements)
        {
            var atCheck = step is { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call } ? flow.AtCall(state, call) : state;
            Judge(atCheck, step, replacements);
            parts ??= new(graph.Blocks.SelectMany(block => block.Steps).SelectMany(each => SlotIdentity.Parts(each.Node)), ReferenceEqualityComparer.Instance);
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression part } && parts.Contains(part) && !SlotReads.HasTupleSlots(part.Type))
            {
                evaluated[part] = flow.Transfer(state, step);
            }

            if(step is { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Local: SlotCapture capture } }
                && SlotReads.Handed(flow.Transfer(state, step), capture) is { } kept)
            {
                context.Refinements.Keep(capture, kept);
            }
        }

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

        private void NeedElement(FactState state, ForEachStatement loop, IMistType element)
        {
            if(loop.ElementConversion is null && element is not ErrorType
                && SlotIdentity.Judge(state, element, loop.Variable.Type, through: null, factReading, budget, Met(SlotMeeting.Fit with { TargetSite = loop.Variable.DeclarationNode })) is { } unproven)
            {
                ReportClosing(unproven, loop.Collection.Node, [loop.Collection]);
                return;
            }

            if(OwesElementRefinement(loop, element))
            {
                NeedRefinement(
                    state, (Expression?)loop.ElementConversion ?? new ElementReadExpression(loop.Collection.Node, element), loop.Variable.Type, loop.Collection,
                    onConstraint: null, measured: null, Reading.None);
            }
        }

        private static bool OwesElementRefinement(ForEachStatement loop, IMistType? element)
        {
            return element is not null and not ErrorType && Refined(loop.Variable.Type) && !ReferenceEquals(element, loop.Variable.Type);
        }

        private void NeedSignature(FactState state, FunctionReferenceExpression reference, IFunctionType target)
        {
            var written = SlotMeeting.Inside(reference.Captures, reference.TypeArguments);
            var signature = SlotMeeting.Fit with { WrittenSignatureCaptures = written };
            var taking = signature with { Exact = reference.Captures, Receiver = reference.Receiver, Inner = written, Path = reference.ReceiverPath };
            var pairs = target.ParameterTypes.Zip(reference.ClosedParameterTypes)
                .Select((pair, i) => (Source: pair.First, Target: pair.Second, Meeting: taking with { Declared = SlotIdentity.Declared(reference.Method, i) }));

            if(reference.ClosedReturnType is { } returned)
            {
                pairs = pairs.Append((returned, target.ReturnType, signature));
            }

            foreach(var (source, met, meeting) in pairs)
            {
                if(source is not ErrorType && SlotIdentity.Judge(state, source, met, through: null, factReading, budget, Met(meeting)) is { } unproven)
                {
                    ReportClosing(unproven, reference.Node, [reference]);
                    return;
                }
            }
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

        private static IEnumerable<(IMistType Element, LocalVariable Target)> Deconstructed(TupleDeconstructionStatement deconstruction)
        {
            var elements = deconstruction.Initializer.Type switch
            {
                INamedTupleType named => named.Underlying.ElementTypes,
                ITupleType tuple => tuple.ElementTypes,
                _ => null,
            };

            if(elements is null || elements.Count != deconstruction.Targets.Count)
            {
                yield break;
            }

            for(var i = 0; i < elements.Count; i++)
            {
                if(deconstruction.ElementConversions[i] is null)
                {
                    yield return (elements[i], deconstruction.Targets[i]);
                }
            }
        }
    }
}
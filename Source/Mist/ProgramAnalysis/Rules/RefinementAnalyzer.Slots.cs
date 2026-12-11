using Mist.Common.Diagnostics;
using Mist.Generated;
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
    private static SyntaxNode? ReturnSite(Method? method)
    {
        return method?.DeclarationNode switch
        {
            MethodDeclarationNode declaration => declaration.ReturnType,
            LocalFunctionDeclarationNode declaration => declaration.ReturnType,
            OperatorDeclarationNode declaration => declaration.ReturnType,
            _ => null,
        };
    }

    private sealed partial class Proving
    {
        private readonly Dictionary<Expression, FactState> evaluated = new(ReferenceEqualityComparer.Instance);

        private readonly HashSet<Expression> refused = new(ReferenceEqualityComparer.Instance);

        private HashSet<Expression>? parts;

        public void Judge(FlowGraph graph, FactState entry, IReadOnlyList<Parameter>? parameters = null)
        {
            if(written?.HasSitesIn(graph) != true && !NeedsFacts(graph))
            {
                foreach(var (node, nested) in graph.Nested)
                {
                    JudgeNested(node, nested);
                }

                return;
            }

            entry = Prepare(entry with { Unseen = holders.Unseen }, graph, parameters ?? []);
            var flow = new FactFlow(holders, lifted, effects, graph, alternativeCap);
            var solution = FlowSolution<FactState>.Solve(graph, flow, entry);

            // A hoisted call can need the verdict of a signature written later in this graph.
            written?.JudgeIn(graph, solution);
            solution.Replay((state, step) => Replayed(graph, flow, state, step));
        }

        private void JudgeNested(object node, FlowGraph graph)
        {
            new Proving(context, lifted, effects, holders, matchLimit, budget, alternativeCap, sites, written,
                ReturnSite((node as LocalFunctionStatement)?.Function)).Judge(graph, FactFlow.Nothing);
        }

        private void Replayed(FlowGraph graph, FactFlow flow, FactState state, FlowStep step)
        {
            Judge(graph, state, step);
            parts ??= new(graph.Blocks.SelectMany(block => block.Steps).SelectMany(each => SlotIdentity.Parts(each.Node)), ReferenceEqualityComparer.Instance);
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression part } && parts.Contains(part))
            {
                evaluated[part] = flow.Transfer(state, step);
            }

            if(step is { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Local: SlotCapture capture } }
                && SlotReads.Handed(flow.Transfer(state, step), capture) is { } kept)
            {
                context.Refinements.Keep(capture, kept);
            }
        }

        private void NeedClosing(FactState state, Expression value, IMistType target)
        {
            if(value.Type is not ErrorType && SlotIdentity.Judge(state, value, target, factReading, budget, Met(null)) is { } unproven)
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

        private void NeedSignature(FactState state, FunctionReferenceExpression reference, IFunctionType target)
        {
            var taking = new SlotMeeting(reference.Captures, Receiver: reference.Receiver) { Inner = SlotMeeting.Inside(reference.Captures, reference.TypeArguments) };
            var pairs = target.ParameterTypes.Zip(reference.ClosedParameterTypes)
                .Select((pair, i) => (Source: pair.First, Target: pair.Second, Meeting: taking with { Declared = SlotIdentity.Declared(reference.Method, i) }));

            if(reference.ClosedReturnType is { } returned)
            {
                pairs = pairs.Append((returned, target.ReturnType, SlotMeeting.Fit));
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
                ProgramAnalysisDiagnostics.ClosingNotProven, at, about, source, target, new NameValue(unproven.Left), new NameValue(unproven.Right), RefinementFindings.Case(unproven.Proof),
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
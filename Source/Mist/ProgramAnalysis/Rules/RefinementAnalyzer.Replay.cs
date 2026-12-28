using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        private delegate void Check(FactState state, Lazy<ReplacementFacts> replacements);

        private readonly record struct StepProof(Check? Before, Action<FactState>? After)
        {
            public static StepProof ReplayOnly => new(null, null);
        }

        private sealed record BodyProof(
            Proving Prover, FlowGraph Graph, IReadOnlyDictionary<FlowStep, StepProof> Steps,
            IReadOnlyDictionary<object, Lazy<BodyProof>> Nested)
        {
            public bool HasRequests => Steps.Count != 0 || Nested.Values.Any(child => child.Value.HasRequests);
        }

        public void Judge(FlowGraph graph, NestedCalls calls, FactState entry, TupleRefinementSites tuples, IReadOnlyList<Parameter> parameters)
        {
            Replay(Plan(graph, tuples), calls, entry, parameters);
        }

        private BodyProof Plan(FlowGraph graph, TupleRefinementSites tuples)
        {
            var steps = new Dictionary<FlowStep, StepProof>();
            var reachable = graph.ReachableBlocks().ToHashSet();
            foreach(var block in graph.Blocks)
            {
                var reached = reachable.Contains(block);
                foreach(var step in block.Steps)
                {
                    // The first request makes replay responsible for deciding which nested bodies were launched.
                    if(!reached && steps.Count != 0)
                    {
                        break;
                    }

                    if(Requests(step, tuples) is { } proof)
                    {
                        steps[step] = proof;
                    }
                }
            }

            var children = new Dictionary<object, Lazy<BodyProof>>(ReferenceEqualityComparer.Instance);
            foreach(var (node, nested) in graph.Nested)
            {
                children[node] = new Lazy<BodyProof>(() =>
                {
                    var function = (node as LocalFunctionStatement)?.Function;
                    var prover = new Proving(context, lifted, effects, holders, matchLimit, budget, alternativeCap, sites, written, SlotIdentity.ReturnSite(function));
                    return prover.Plan(nested, tuples);
                });
            }

            return new BodyProof(this, graph, steps, children);
        }

        private void Replay(BodyProof body, NestedCalls calls, FactState entry, IReadOnlyList<Parameter> parameters)
        {
            var graph = body.Graph;
            var lent = body.Nested.Where(pair => holders.Objects.LentTo(pair.Key).Count > 0 && pair.Value.Value.HasRequests)
                .Select(pair => pair.Key).ToHashSet(ReferenceEqualityComparer.Instance);
            var needsReplay = lent.Count > 0 || written?.HasSitesInOrBelow(graph) == true || body.Steps.Count != 0;
            NestedEntries? nestedEntries = null;
            if(needsReplay)
            {
                var flow = new FactFlow(context.Graphs, holders, lifted, effects, graph, alternativeCap);
                var solution = flow.Solve(graph, entry, parameters);

                written?.JudgeIn(graph, solution);
                nestedEntries = graph.Nested.Count == 0 ? null : new NestedEntries(graph, calls, flow, written, lent);
                var replacements = new Lazy<ReplacementFacts>(() => new ReplacementFacts(graph, flow, solution));
                var parts = graph.Blocks.Where(solution.Reaches).SelectMany(block => block.Steps)
                    .SelectMany(step => SlotIdentity.Parts(step.Node)).ToHashSet(ReferenceEqualityComparer.Instance);
                solution.Replay((state, step) =>
                {
                    nestedEntries?.Record(state, step);
                    if(body.Steps.TryGetValue(step, out var proof) && proof.Before is { } check)
                    {
                        var atCheck = step is { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call } ? flow.AtCall(state, call) : state;
                        check(atCheck, replacements);
                    }
                }, (state, step) =>
                {
                    if(step is { Kind: FlowStepKind.Evaluate, Node: Expression value } && (parts.Contains(value) || SlotReads.HasTupleSlots(value.Type)))
                    {
                        evaluated[value] = state;
                    }

                    if(body.Steps.TryGetValue(step, out var proof))
                    {
                        proof.After?.Invoke(state);
                    }
                });
                nestedEntries?.RecordUncalled(solution);
            }

            foreach(var (node, child) in body.Nested)
            {
                var entryFacts = nestedEntries?.At(node);
                if(!needsReplay || node is LocalFunctionStatement || entryFacts is not null)
                {
                    var nested = child.Value;
                    nested.Prover.Replay(nested, calls, entryFacts ?? FactFlow.Nothing, (node as LocalFunctionStatement)?.Function.ParametersList ?? []);
                }
            }
        }
    }
}
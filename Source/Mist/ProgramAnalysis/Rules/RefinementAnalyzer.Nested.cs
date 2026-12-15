using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private static FactState ImmutableEntry(FactState state)
    {
        return FactFlow.Nothing with
        {
            Bag = state.Bag,
            Bindings = state.Bindings.Remove(state.Bindings.Order.Where(holder => !ImmutableHolder(holder))),
        };
    }

    private static bool ImmutableHolder(object holder)
    {
        return holder is TypeParameter { IsDependent: true }
            or Parameter { Modifier: { IsReadonly: true, IsRef: false, Direction: ByRefDirection.None } };
    }

    private sealed class NestedEntries(FlowGraph graph, FactFlow flow, WrittenClosings? written)
    {
        private readonly HashSet<object> needsFacts = graph.Nested.Where(pair => written?.HasSitesInOrBelow(pair.Value) == true)
            .Select(pair => pair.Key).ToHashSet(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<object, FactState> entries = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<object, List<object>> launches = new(ReferenceEqualityComparer.Instance);

        private Dictionary<Method, (LocalFunctionStatement Function, FlowGraph Body)>? functions;

        public FactState? At(object node)
        {
            return entries.GetValueOrDefault(node);
        }

        public void Record(FactState state, FlowStep step)
        {
            if(step.Kind != FlowStepKind.Evaluate || LaunchOf(graph, step.Node) is not { } launch)
            {
                return;
            }

            RecordLaunch(launch, state);
            if(step.Node is LambdaExpression or AsyncBlockExpression)
            {
                _ = entries.TryAdd(step.Node, FactFlow.Nothing);
            }
        }

        public void RecordUncalled(FlowSolution<FactState> solution)
        {
            var uncalled = graph.LocalFunctionSites.Where(pair => needsFacts.Contains(pair.Key) && !entries.ContainsKey(pair.Key))
                .ToLookup(pair => pair.Value, pair => pair.Key);
            solution.ReplaySites(uncalled.Select(group => group.Key), FactFlow.Nothing, (site, state) =>
            {
                foreach(var function in uncalled[site])
                {
                    entries[function] = ImmutableEntry(state);
                }
            });
        }

        private void RecordLaunch((object Node, FlowGraph Body) launch, FactState state)
        {
            if(needsFacts.Count == 0)
            {
                return;
            }

            if(!launches.TryGetValue(launch.Node, out var targets))
            {
                launches[launch.Node] = targets = LaunchedBy(launch);
            }

            if(targets.Count == 0)
            {
                return;
            }

            var entry = ImmutableEntry(state);
            foreach(var target in targets)
            {
                entries[target] = entries.TryGetValue(target, out var previous) ? flow.Join(previous, entry) : entry;
            }
        }

        private List<object> LaunchedBy((object Node, FlowGraph Body) launch)
        {
            // A hoisted function can run through a sibling call or delegate before its declaration is reached.
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var pending = new Stack<(object Node, FlowGraph Body)>();
            pending.Push(launch);
            while(pending.TryPop(out var next))
            {
                if(!seen.Add(next.Node))
                {
                    continue;
                }

                foreach(var step in next.Body.ReachableBlocks().SelectMany(block => block.Steps))
                {
                    if(step.Kind == FlowStepKind.Evaluate && LaunchOf(next.Body, step.Node) is { } entered)
                    {
                        pending.Push(entered);
                    }
                }
            }

            return seen.Where(needsFacts.Contains).ToList();
        }

        private (object Node, FlowGraph Body)? LaunchOf(FlowGraph body, object node)
        {
            if(node is LambdaExpression or AsyncBlockExpression && body.Nested.TryGetValue(node, out var nested))
            {
                return (node, nested);
            }

            if(needsFacts.Count != 0 && LocalFunctionReads.Entered(node) is { } method)
            {
                functions ??= LocalFunctionReads.Functions(graph).ToDictionary(pair => pair.Function.Function);
                if(functions.TryGetValue(method, out var function))
                {
                    return (function.Function, function.Body);
                }
            }

            return null;
        }
    }
}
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

        private readonly Dictionary<Method, LocalFunctionStatement> functions = graph.Nested.Keys.OfType<LocalFunctionStatement>()
            .ToDictionary(function => function.Function);

        private readonly Dictionary<object, FactState> entries = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<object, List<object>> launches = new(ReferenceEqualityComparer.Instance);

        public FactState? At(object node)
        {
            return entries.GetValueOrDefault(node);
        }

        public void Record(FactState state, FlowStep step)
        {
            if(step.Kind != FlowStepKind.Evaluate)
            {
                return;
            }

            if(step.Node is LambdaExpression or AsyncBlockExpression && graph.Nested.ContainsKey(step.Node))
            {
                RecordLaunch(step.Node, state);
                _ = entries.TryAdd(step.Node, FactFlow.Nothing);
            }
            else if(LocalFunctionReads.Entered(step.Node) is { } method && functions.TryGetValue(method, out var function))
            {
                RecordLaunch(function, state);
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

        private void RecordLaunch(object node, FactState state)
        {
            if(needsFacts.Count == 0)
            {
                return;
            }

            if(!launches.TryGetValue(node, out var targets))
            {
                launches[node] = targets = LaunchedBy(node);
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

        private List<object> LaunchedBy(object node)
        {
            // A hoisted function can run through a sibling call or delegate before its declaration is reached.
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var pending = new Stack<object>();
            pending.Push(node);
            while(pending.TryPop(out var next))
            {
                if(seen.Add(next))
                {
                    foreach(var method in ReferencedFunctions(graph.Nested[next]))
                    {
                        if(functions.TryGetValue(method, out var function))
                        {
                            pending.Push(function);
                        }
                    }
                }
            }

            return seen.Where(needsFacts.Contains).ToList();
        }

        private static IEnumerable<Method> ReferencedFunctions(FlowGraph graph)
        {
            return graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate)
                .Select(step => LocalFunctionReads.Entered(step.Node)).OfType<Method>()
                .Concat(graph.Nested.Values.SelectMany(ReferencedFunctions));
        }
    }
}
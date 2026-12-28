using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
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

    private sealed class NestedEntries(FlowGraph graph, NestedCalls nested, FactFlow flow, WrittenClosings? written, IReadOnlyCollection<object> lent)
    {
        private readonly HashSet<object> needsFacts = graph.Nested.Where(pair => written?.HasSitesInOrBelow(pair.Value) == true)
            .Select(pair => pair.Key).ToHashSet(ReferenceEqualityComparer.Instance);

        private readonly FactFlow.ClosureEntries reached = new();

        private readonly Dictionary<object, FactState> entries = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<object, List<object>> launches = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<object, List<ImmutableDictionary<LocalVariable, Value>>> calls = new(ReferenceEqualityComparer.Instance);

        public FactState? At(object node)
        {
            var entry = entries.GetValueOrDefault(node);
            return calls.TryGetValue(node, out var lending) ? flow.Lent(entry ?? FactFlow.Nothing, lending) : entry;
        }

        public void Record(FactState state, FlowStep step)
        {
            if(step.Kind != FlowStepKind.Evaluate || nested.LaunchAt(graph, step.Node) is not { } launch)
            {
                return;
            }

            foreach(var target in Targets(launch))
            {
                reached.Record(target, state);
            }
        }

        public void Complete(FlowSolution<FactState> solution)
        {
            foreach(var (target, states) in reached.All)
            {
                if(lent.Contains(target))
                {
                    calls[target] = states.ConvertAll(state => flow.Lending(state, target));
                }

                if(needsFacts.Contains(target))
                {
                    entries[target] = states.Select(ImmutableEntry).Aggregate(flow.Join);
                }
            }

            var uncalled = graph.LocalFunctionSites.Where(pair => needsFacts.Contains(pair.Key) && !entries.ContainsKey(pair.Key))
                .ToLookup(pair => pair.Value, pair => pair.Key);
            solution.ReplaySites(uncalled.Select(group => group.Key), FactFlow.Nothing, (site, state) =>
            {
                foreach(var function in uncalled[site])
                {
                    entries[function] = ImmutableEntry(state);
                }
            });

            foreach(var function in lent.Where(function => !calls.ContainsKey(function)))
            {
                calls[function] = [flow.LendingUncalled(function)];
            }
        }

        private List<object> Targets(object launch)
        {
            if(needsFacts.Count == 0 && lent.Count == 0)
            {
                return [];
            }

            if(!launches.TryGetValue(launch, out var targets))
            {
                launches[launch] = targets = nested.LaunchedBy(graph, launch)
                    .Where(node => needsFacts.Contains(node) || lent.Contains(node)).ToList();
            }

            return targets;
        }
    }
}
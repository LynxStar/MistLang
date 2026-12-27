using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public static void CheckOptionalReads(FlowGraphs flowGraphs, object root, FlowGraph graph, BodyHolders holders, LiftedReturns lifted, FieldEffects effects,
        IReadOnlyList<Parameter> parameters, Action<LocalReferenceExpression> refuse)
    {
        var bodies = new OptionalBodies(graph, holders, lifted, effects, parameters);
        if(holders.Unseen.OfType<LocalVariable>().Any(local => OptionalUnion.ContainsVoid(local.Type)))
        {
            var (clearing, filling) = bodies.OptionalWrites(flowGraphs);
            holders = holders.WithOptionalWrites(flowGraphs.Compounds, root, clearing, filling);
        }

        CheckOptionalReads(flowGraphs, graph, holders, lifted, effects, parameters, bodies, Nothing, refuse);
    }

    private static void CheckOptionalReads(FlowGraphs flowGraphs, FlowGraph graph, BodyHolders holders, LiftedReturns lifted, FieldEffects effects,
        IReadOnlyList<Parameter> parameters, OptionalBodies bodies, FactState entry, Action<LocalReferenceExpression> refuse)
    {
        var captures = graph.Nested.Select(pair => (pair.Key, Locals: NarrowedLocals(pair.Value).ToHashSet()))
            .Where(pair => pair.Locals.Count != 0).ToDictionary(pair => pair.Key, pair => pair.Locals, ReferenceEqualityComparer.Instance);
        var sites = bodies.ClosureSites(flowGraphs, graph, captures);
        var flow = new FactFlow(flowGraphs, holders, lifted, effects, graph, closureSites: sites);
        var solution = flow.Solve(graph, entry, parameters);
        var lost = new HashSet<(object Closure, LocalVariable Local)>();
        var nestedEntries = new Dictionary<object, HashSet<LocalVariable>>(ReferenceEqualityComparer.Instance);
        var before = Nothing;
        solution.Replay((state, step) =>
        {
            before = state;
            if(state.Bag.Unreachable || step.Kind != FlowStepKind.Evaluate)
            {
                return;
            }

            if(step.Node is LocalReferenceExpression { IsNarrowed: true } read && !flow.ProvesPresent(state, read.Local))
            {
                refuse(read);
            }

            if(!sites.TryGetValue(step.Node, out var closures))
            {
                return;
            }

            foreach(var closure in closures)
            {
                var available = captures[closure].Where(local => flow.ProvesPresent(state, local));
                if(nestedEntries.TryGetValue(closure, out var earlier))
                {
                    earlier.IntersectWith(available);
                }
                else
                {
                    nestedEntries.Add(closure, available.ToHashSet());
                }
            }
        }, (state, step) =>
        {
            if(step.Kind is not (FlowStepKind.Evaluate or FlowStepKind.Run) || before.Bag.Unreachable || state.Bag.Unreachable)
            {
                return;
            }

            foreach(var closure in before.SeenClosures)
            {
                foreach(var local in captures[closure])
                {
                    var key = new Presence(local);
                    if(!ReferenceEquals(before.Bindings.Get(key), state.Bindings.Get(key)) && !flow.ProvesPresent(state, local))
                    {
                        _ = lost.Add((closure, local));
                    }
                }
            }
        });

        foreach(var (introducer, available) in nestedEntries)
        {
            var outsideWrites = lost.Where(change => ReferenceEquals(change.Closure, introducer)).Select(change => change.Local).ToHashSet();
            var nestedEntry = Nothing;
            // A suspended closure can resume after an enclosing write to its capture.
            foreach(var local in available.Except(outsideWrites))
            {
                nestedEntry = flow.SetPresence(nestedEntry, local, new Term(1));
            }

            CheckOptionalReads(flowGraphs, graph.Nested[introducer], holders.WithOutsideOptionalWrites(outsideWrites), lifted, effects, [], bodies, nestedEntry, refuse);
        }
    }

    private static IEnumerable<LocalVariable> NarrowedLocals(FlowGraph graph)
    {
        return graph.Blocks.SelectMany(block => block.Steps)
            .Select(step => step.Node).OfType<LocalReferenceExpression>().Where(read => read.IsNarrowed).Select(read => read.Local)
            .Concat(graph.Nested.Values.SelectMany(NarrowedLocals));
    }
}
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public static void CheckOptionalReads(object root, FlowGraph graph, BodyHolders holders, LiftedReturns lifted, FieldEffects effects,
        IReadOnlyList<Parameter> parameters, Action<LocalReferenceExpression> refuse)
    {
        if(holders.Unseen.OfType<LocalVariable>().Any(local => OptionalUnion.ContainsVoid(local.Type)))
        {
            var reached = new HashSet<object>(ReferenceEqualityComparer.Instance);
            ReachNestedWrites(graph, holders, lifted, effects, parameters, reached);
            holders = holders.WithOptionalWrites(root, reached);
        }

        CheckOptionalReads(graph, holders, lifted, effects, parameters, Nothing, refuse);
    }

    private static void CheckOptionalReads(FlowGraph graph, BodyHolders holders, LiftedReturns lifted, FieldEffects effects,
        IReadOnlyList<Parameter> parameters, FactState entry, Action<LocalReferenceExpression> refuse)
    {
        var captures = graph.Nested.Select(pair => (pair.Key, Locals: NarrowedLocals(pair.Value).ToHashSet()))
            .Where(pair => pair.Locals.Count != 0).ToDictionary(pair => pair.Key, pair => pair.Locals, ReferenceEqualityComparer.Instance);
        var sites = ClosureSites(graph, captures.Keys);
        var flow = new FactFlow(holders, lifted, effects, graph, closureSites: sites);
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

            if(sites.TryGetValue(step.Node, out var closure))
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
                nestedEntry = SetPresence(nestedEntry, local, new Term(1));
            }

            CheckOptionalReads(graph.Nested[introducer], holders.WithOutsideOptionalWrites(outsideWrites), lifted, effects, [], nestedEntry, refuse);
        }
    }

    private static void ReachNestedWrites(FlowGraph graph, BodyHolders holders, LiftedReturns lifted, FieldEffects effects,
        IReadOnlyList<Parameter> parameters, HashSet<object> reached)
    {
        var solution = new FactFlow(holders, lifted, effects, graph).Solve(graph, Nothing, parameters);
        solution.Replay((state, step) =>
        {
            if(!state.Bag.Unreachable && step.Kind is FlowStepKind.Evaluate or FlowStepKind.Declare or FlowStepKind.Run)
            {
                _ = reached.Add(step.Node);
            }
        });

        foreach(var (introducer, nested) in graph.Nested)
        {
            if(reached.Contains(introducer) || introducer is LocalFunctionStatement)
            {
                ReachNestedWrites(nested, holders, lifted, effects, [], reached);
            }
        }
    }

    private static Dictionary<object, object> ClosureSites(FlowGraph graph, IEnumerable<object> introducers)
    {
        var sites = introducers.ToDictionary(node => node, node => node, ReferenceEqualityComparer.Instance);
        var functions = sites.Keys.OfType<LocalFunctionStatement>().ToDictionary(function => function.Function);
        if(functions.Count != 0)
        {
            foreach(var reference in graph.Blocks.SelectMany(block => block.Steps).Select(step => step.Node).OfType<MethodReferenceExpression>())
            {
                if(functions.TryGetValue(reference.Method.SourceDeclaration ?? reference.Method, out var function))
                {
                    sites[reference] = function;
                }
            }
        }

        return sites;
    }

    private static IEnumerable<LocalVariable> NarrowedLocals(FlowGraph graph)
    {
        return graph.Blocks.SelectMany(block => block.Steps)
            .Select(step => step.Node).OfType<LocalReferenceExpression>().Where(read => read.IsNarrowed).Select(read => read.Local)
            .Concat(graph.Nested.Values.SelectMany(NarrowedLocals));
    }
}
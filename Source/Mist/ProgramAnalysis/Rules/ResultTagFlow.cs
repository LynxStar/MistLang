using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ResultTagFlow(BodyHolders holders, LiftedReturns lifted, FieldEffects effects)
{
    private readonly Dictionary<ResultIdentityExpression, ResultCase> proven = new(ReferenceEqualityComparer.Instance);

    public static IReadOnlyDictionary<ResultIdentityExpression, ResultCase> Proven(FlowGraphs flowGraphs, object root, FlowGraph graph, LiftedReturns lifted, FieldEffects effects)
    {
        var flow = new ResultTagFlow(BodyHolders.Of(root, flowGraphs), lifted, effects);
        if(BodyWalker.DescendantsAndSelf(root).OfType<MemberAccessExpression>().Any(access => ResultTypes.IsPayload(access.Member)))
        {
            flow.Solve(flowGraphs, graph, FactFlow.Nothing);
        }

        return flow.proven;
    }

    private void Solve(FlowGraphs flowGraphs, FlowGraph graph, FactState entry)
    {
        var flow = new FactFlow(flowGraphs, holders, lifted, effects, graph);
        var calls = new FactFlow.ClosureEntries();
        var declarations = new Dictionary<object, FactState>(ReferenceEqualityComparer.Instance);
        var rewritten = new HashSet<(LocalVariable Local, int Depth)>();
        flow.Solve(graph, entry, []).Replay((state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: ResultIdentityExpression identity } && FactFlow.PayloadCase(state, identity.Operand) is { } selected)
            {
                proven[identity] = selected;
            }

            if(step.Kind == FlowStepKind.Evaluate && Entered(graph, step.Node) is { } closure)
            {
                if(step.Node is LocalFunctionStatement)
                {
                    declarations[closure] = state;
                }
                else
                {
                    calls.Record(closure, state);
                }
            }
        }, (before, state, step) =>
        {
            if(graph.Nested.Count != 0 && step.Kind is FlowStepKind.Evaluate or FlowStepKind.Run)
            {
                rewritten.UnionWith(before.Bindings.Order.OfType<LocalVariable>()
                    .Where(local => !ReferenceEquals(before.Bindings.Get(local), state.Bindings.Get(local))).Select(local => (local, before.CheckingDepth)));
            }
        });

        foreach(var (closure, states) in calls.All)
        {
            declarations[closure] = states.Aggregate(flow.Join);
        }

        var indirect = graph.Nested.Keys.SelectMany(BodyWalker.DescendantsAndSelf).Select(LocalFunctionReads.Entered).OfType<Method>().ToHashSet();
        foreach(var (node, nested) in graph.Nested)
        {
            var seen = node is not LocalFunctionStatement { Function: var function } || !indirect.Contains(function);
            var captured = declarations.GetValueOrDefault(node);
            Solve(flowGraphs, nested, seen && captured is not null ? Captured(captured, rewritten) : FactFlow.Nothing);
        }
    }

    private static object? Entered(FlowGraph graph, object node)
    {
        return graph.Nested.ContainsKey(node) ? node
            : LocalFunctionReads.Entered(node) is { } method
                ? graph.Nested.Keys.OfType<LocalFunctionStatement>().FirstOrDefault(function => ReferenceEquals(function.Function, method)) : null;
    }

    // The closure can run after any write the enclosing body makes, wherever that write stands.
    private static FactState Captured(FactState state, HashSet<(LocalVariable Local, int Depth)> rewritten)
    {
        return FactFlow.Nothing with
        {
            Bag = state.Bag,
            Details = state.Details,
            Bindings = state.Bindings.Remove(state.Bindings.Order.Where(holder => holder switch
            {
                LocalVariable local => local.Parameter?.Modifier.IsRef == true || rewritten.Contains((local, state.CheckingDepth)),
                MemberHolder { Member: Property { DeclaringType: { } declaring } } => !ResultTypes.IsResult(declaring),
                _ => true,
            }).ToList()),
        };
    }
}
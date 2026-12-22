using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where a local that names the value may still hold it, once the body also gives that local something else. A nested
/// function starts from what its locals held where it was made or named, since it can run from there on. A local it
/// captures that is given the value inside a nested function, or while one may already run, has no order to follow and
/// always holds it. What a local function returns is judged by what its locals held at that call.
/// </summary>
internal sealed class ValueFlow : IFlowLattice<ImmutableHashSet<object>>
{
    private static readonly object Running = new();

    private readonly ValueNames names;
    private readonly HashSet<object> captured = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> unordered = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalReferenceExpression> reached = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalReferenceExpression> held = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, ImmutableHashSet<object>> calls = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, FlowGraph> functions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FlowGraph, ImmutableHashSet<object>> entries = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<FlowGraph> pending = new();

    public ValueFlow(ValueNames names, ValueBody body)
    {
        this.names = names;
        captured.UnionWith(names.Nodes.Where(node => node is LambdaExpression or AsyncBlockExpression or LocalFunctionStatement)
            .SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>().Select(reference => ValueNames.KeyOf(reference.Local)));

        var entry = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);
        entry = body.Value is Parameter or LocalVariable ? entry.Add(ValueNames.KeyOf(body.Value)) : entry;
        var graph = FlowGraphs.Shared.GraphOf(body.Root);

        int known;
        do
        {
            known = unordered.Count;
            entries.Clear();
            Enter(graph, entry);
            while(pending.TryPop(out var next))
            {
                Follow(next);
            }
        }
        while(unordered.Count != known);
    }

    public bool Holds(LocalReferenceExpression reference)
    {
        return held.Contains(reference) || !reached.Contains(reference);
    }

    public bool HoldsAt(object call, LocalReferenceExpression reference)
    {
        return !calls.TryGetValue(call, out var state) || IsHeld(state, reference);
    }

    public ImmutableHashSet<object> Join(ImmutableHashSet<object> left, ImmutableHashSet<object> right)
    {
        return left.Union(right);
    }

    public bool Same(ImmutableHashSet<object> left, ImmutableHashSet<object> right)
    {
        return left.SetEquals(right);
    }

    public ImmutableHashSet<object> Transfer(ImmutableHashSet<object> state, FlowStep step)
    {
        foreach(var (local, isValue) in Given(state, step))
        {
            state = isValue ? state.Add(local) : state.Remove(local);
        }

        return FunctionIn(step) is null ? state : state.Add(Running);
    }

    private void Enter(FlowGraph graph, ImmutableHashSet<object> state)
    {
        var known = entries.GetValueOrDefault(graph);
        var joined = known is null ? state : known.Union(state);
        if(known is null || !Same(known, joined))
        {
            entries[graph] = joined;
            pending.Push(graph);
        }
    }

    private void Follow(FlowGraph graph)
    {
        foreach(var (introducer, nested) in graph.Nested)
        {
            functions[introducer is LocalFunctionStatement { Function: var function } ? function : introducer] = nested;
        }

        FlowSolution<ImmutableHashSet<object>>.Solve(graph, this, entries[graph]).Replay(Judge);
    }

    private void Judge(ImmutableHashSet<object> state, FlowStep step)
    {
        if(step.Kind is not (FlowStepKind.Evaluate or FlowStepKind.Declare or FlowStepKind.Bind))
        {
            return;
        }

        var named = step.Node is LocalReferenceExpression evaluated ? [evaluated]
            : ValueNames.Stores(step.Node).SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>();
        foreach(var reference in named)
        {
            _ = reached.Add(reference);
            _ = IsHeld(state, reference) && held.Add(reference);
        }

        if(FunctionIn(step) is { } function)
        {
            Enter(function, state.Add(Running));
            calls[step.Node] = calls.TryGetValue(step.Node, out var earlier) ? earlier.Union(state) : state;
        }

        if(state.Contains(Running))
        {
            unordered.UnionWith(Given(state, step).Where(given => given.IsValue && captured.Contains(given.Local)).Select(given => given.Local));
        }
    }

    private List<(object Local, bool IsValue)> Given(ImmutableHashSet<object> state, FlowStep step)
    {
        return names.Under(reference => IsHeld(state, reference), () => (step switch
        {
            { Kind: FlowStepKind.Bind, Variable: { } bound } => [(bound, step.BindingElements is null && step.BindingSource is { } source ? names.SharedOf(source) : null)],
            { Kind: FlowStepKind.Evaluate or FlowStepKind.Declare, Node: not IsPatternExpression } => names.Given(step.Node),
            _ => [],
        }).Where(given => names.IsTracked(given.Local)).Select(given => (ValueNames.KeyOf(given.Local), given.Owner is not null)).ToList());
    }

    private bool IsHeld(ImmutableHashSet<object> state, LocalReferenceExpression reference)
    {
        var local = ValueNames.KeyOf(reference.Local);
        return state.Contains(local) || unordered.Contains(local);
    }

    private FlowGraph? FunctionIn(FlowStep step)
    {
        return step.Kind is not FlowStepKind.Evaluate ? null : functions.GetValueOrDefault(step.Node switch
        {
            InvocationExpression { Method: { } method } => method.SourceDeclaration ?? method,
            FunctionReferenceExpression { Method: { } method } => method.SourceDeclaration ?? method,
            var node => node,
        });
    }
}
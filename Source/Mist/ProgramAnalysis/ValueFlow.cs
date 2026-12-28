using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Where a local that names the value may still hold it, once the body also gives that local something else. A nested
/// function starts from what its locals held where it was made or named, since it can run from there on. A local that one
/// function gives the value has no order to follow in any other, nor in a function that can run again and find it there.
/// In the body that declares it, its own assignments keep theirs. What a local function returns is judged by what its
/// locals held at that call.
/// </summary>
internal sealed class ValueFlow
{
    private readonly FlowGraphs flowGraphs;

    private static readonly object Running = new();

    private readonly ValueNames names;
    private readonly ValueBody body;
    private readonly Dictionary<object, HashSet<object>> givers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<object>> declaredIn = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalReferenceExpression, object> within = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalReferenceExpression> reached = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalReferenceExpression> held = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (object Function, ImmutableHashSet<object> State)> calls = new(ReferenceEqualityComparer.Instance);
    private readonly NestedCalls nested;
    private readonly Dictionary<FlowGraph, ImmutableHashSet<object>> entries = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<(FlowGraph Graph, object Introducer)> pending = new();
    private bool grew;
    private bool isSettled;

    public ValueFlow(FlowGraphs flowGraphs, ValueNames names, ValueBody body)
    {
        this.flowGraphs = flowGraphs;
        this.names = names;
        this.body = body;

        nested = flowGraphs.NestedOf(body.Root);
        foreach(var scope in nested.Source.Scopes)
        {
            declaredIn[scope.Node] = scope.Own.Select(ValueNames.KeyOf).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach(var reference in scope.Inside.OfType<LocalReferenceExpression>())
            {
                within[reference] = scope.Node;
            }
        }
    }

    public void Solve()
    {
        var entry = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);
        entry = body.Value is Parameter or LocalVariable ? entry.Add(ValueNames.KeyOf(body.Value)) : entry;
        var graph = flowGraphs.GraphOf(body.Root);

        while(true)
        {
            grew = false;
            entries.Clear();
            Enter(graph, body.Root, entry);
            while(pending.TryPop(out var next))
            {
                Follow(next.Graph, new BodyFlow(this, next.Introducer));
            }

            if(!grew && isSettled)
            {
                return;
            }

            isSettled |= !grew;
        }
    }

    public bool Holds(LocalReferenceExpression reference)
    {
        return held.Contains(reference) || (isSettled && !reached.Contains(reference));
    }

    public bool HoldsAt(object call, LocalReferenceExpression reference)
    {
        return Holds(reference) && (IsOwn(within.GetValueOrDefault(reference, body.Root), reference)
            || (calls.TryGetValue(call, out var at) ? IsHeld(at.State.Add(Running), at.Function, reference) : isSettled));
    }

    private sealed class BodyFlow(ValueFlow flow, object function) : IFlowLattice<ImmutableHashSet<object>>
    {
        public ValueNames.Lookup At(ImmutableHashSet<object> state)
        {
            return new ValueNames.Lookup(function, reference => flow.IsHeld(state, function, reference), flow);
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
            foreach(var (local, isValue) in flow.Given(At(state), step))
            {
                state = isValue ? state.Add(local) : state.Remove(local);
            }

            return flow.FunctionIn(step) is null ? state : state.Add(Running);
        }
    }

    private void Enter(FlowGraph graph, object introducer, ImmutableHashSet<object> state)
    {
        var known = entries.GetValueOrDefault(graph);
        var joined = known is null ? state : known.Union(state);
        if(known is null || !known.SetEquals(joined))
        {
            entries[graph] = joined;
            pending.Push((graph, introducer));
        }
    }

    private void Follow(FlowGraph graph, BodyFlow current)
    {
        FlowSolution<ImmutableHashSet<object>>.Solve(graph, current, entries[graph]).Replay((state, step) => Judge(current.At(state), state, step));
    }

    private void Judge(ValueNames.Lookup lookup, ImmutableHashSet<object> state, FlowStep step)
    {
        if(step.Kind is not (FlowStepKind.Evaluate or FlowStepKind.Declare or FlowStepKind.Bind))
        {
            return;
        }

        var named = step.Node is LocalReferenceExpression evaluated ? [evaluated]
            : SourceWrite.Targets(step.Node).SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalReferenceExpression>();
        foreach(var reference in named)
        {
            _ = reached.Add(reference);
            grew |= lookup.Holds(reference) && held.Add(reference);
        }

        if(FunctionIn(step) is { } function)
        {
            Enter(nested[function], function, state.Add(Running));
            var known = calls.TryGetValue(step.Node, out var earlier) ? earlier.State : state;
            calls[step.Node] = (lookup.Function, known.Union(state));
            grew |= earlier.State is null || !known.SetEquals(calls[step.Node].State);
        }

        if(state.Contains(Running))
        {
            foreach(var (local, _) in Given(lookup, step).Where(given => given.IsValue))
            {
                grew |= (givers.TryGetValue(local, out var known) ? known : givers[local] = new HashSet<object>(ReferenceEqualityComparer.Instance)).Add(lookup.Function);
            }
        }
    }

    private List<(object Local, bool IsValue)> Given(ValueNames.Lookup lookup, FlowStep step)
    {
        return (step switch
        {
            { Kind: FlowStepKind.Bind, Variable: { } bound } => [(bound, step.BindingElements is null && step.BindingSource is { } source ? names.SharedOf(source, lookup) : null)],
            { Kind: FlowStepKind.Evaluate or FlowStepKind.Declare, Node: not IsPatternExpression } => names.Given(step.Node, lookup),
            _ => [],
        }).Where(given => names.IsTracked(given.Local)).Select(given => (ValueNames.KeyOf(given.Local), given.Owner is not null)).ToList();
    }

    private bool IsHeld(ImmutableHashSet<object> state, object function, LocalReferenceExpression reference)
    {
        var local = ValueNames.KeyOf(reference.Local);

        return state.Contains(local) || (state.Contains(Running) && givers.TryGetValue(local, out var giving)
            && giving.Any(giver => !ReferenceEquals(giver, function) || !IsOwn(function, reference)));
    }

    private bool IsOwn(object function, LocalReferenceExpression reference)
    {
        return ReferenceEquals(function, body.Root) || declaredIn[function].Contains(ValueNames.KeyOf(reference.Local));
    }

    private object? FunctionIn(FlowStep step)
    {
        return step.Kind == FlowStepKind.Evaluate ? nested.DeclarationAt(step.Node) : null;
    }
}
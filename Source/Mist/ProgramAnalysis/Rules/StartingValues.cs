using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct StartingValue(Expression? Source, IReadOnlyList<int> Path);

/// <summary>
/// The state is the locals that may still hold the value their binding gave them. Every tracked local
/// enters a body holding it, so a binding form without a flow step of its own is never taken as overwritten.
/// </summary>
internal sealed class StartingValues : IFlowLattice<ImmutableHashSet<LocalVariable>>
{
    private readonly ImmutableHashSet<LocalVariable> tracked;
    private readonly HashSet<LocalReferenceExpression> holding = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, StartingValue> values = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, FlowGraph> functions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, ImmutableHashSet<LocalVariable>> entries = new(ReferenceEqualityComparer.Instance);

    public StartingValues(AnalysisContext context, IEnumerable<LocalVariable> locals)
    {
        tracked = ImmutableHashSet.CreateRange<LocalVariable>(ReferenceEqualityComparer.Instance, locals);
        if(tracked.IsEmpty)
        {
            return;
        }

        foreach(var root in context.Bodies)
        {
            var graph = context.GraphOf(root);
            var local = LocalFunctionReads.Functions(graph).ToList();
            foreach(var (function, body) in local)
            {
                functions[function.Function] = body;
            }

            Walk(graph, tracked);
            foreach(var (function, body) in local.Where(declared => !entries.ContainsKey(declared.Function.Function)))
            {
                Enter(function.Function, body, tracked);
            }
        }
    }

    public StartingValue? HeldBy(LocalReferenceExpression read)
    {
        return holding.Contains(read) ? values.GetValueOrDefault(read.Local, new StartingValue(null, [])) : null;
    }

    public ImmutableHashSet<LocalVariable> Join(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
    {
        return left.Union(right);
    }

    public bool Same(ImmutableHashSet<LocalVariable> left, ImmutableHashSet<LocalVariable> right)
    {
        return left.SetEquals(right);
    }

    public ImmutableHashSet<LocalVariable> Transfer(ImmutableHashSet<LocalVariable> state, FlowStep step)
    {
        return step switch
        {
            { Kind: FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } bound } when tracked.Contains(bound) => state.Add(bound),
            { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression { Target: LocalReferenceExpression { Local: var local } } }
                => state.Remove(local),
            _ => state,
        };
    }

    private void Walk(FlowGraph graph, ImmutableHashSet<LocalVariable> entry)
    {
        FlowSolution<ImmutableHashSet<LocalVariable>>.Solve(graph, this, entry).Replay((state, step) => Record(graph, state, step));
    }

    private void Record(FlowGraph graph, ImmutableHashSet<LocalVariable> state, FlowStep step)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement split, Variable: { } target }:
                var index = split.Targets.ToList().IndexOf(target);
                values[target] = new StartingValue(split.ElementConversions[index] is null ? split.Initializer : null, [index]);
                break;
            case { Kind: FlowStepKind.Bind, Variable: { } bound }:
                values[bound] = new StartingValue(step.BindingSource, step.BindingElements ?? []);
                break;
            case { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read } when state.Contains(read.Local):
                _ = holding.Add(read);
                break;
            case { Kind: FlowStepKind.Evaluate, Node: LambdaExpression or AsyncBlockExpression } when graph.Nested.TryGetValue(step.Node, out var nested):
                Walk(nested, state);
                break;
            case { Kind: FlowStepKind.Evaluate } when LocalFunctionReads.Entered(step.Node) is { } function && functions.TryGetValue(function, out var body):
                Enter(function, body, state);
                break;
        }
    }

    private void Enter(Method function, FlowGraph body, ImmutableHashSet<LocalVariable> state)
    {
        var known = entries.GetValueOrDefault(function);
        var entry = known?.Union(state) ?? state;
        if(known is null || !Same(known, entry))
        {
            entries[function] = entry;
            Walk(body, entry);
        }
    }
}
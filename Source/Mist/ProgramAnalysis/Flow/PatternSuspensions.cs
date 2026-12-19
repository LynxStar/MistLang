using System.Collections.Immutable;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class PatternSuspensions(LifetimePlan plan, IReadOnlyDictionary<object, object>? deferred)
    : IFlowLattice<PatternSuspensions.State>
{
    public static IReadOnlySet<RelevantPatternLifetime> Conflicts(
        FlowGraph graph, LifetimePlan plan, Func<FlowStep, bool>? loweredAwait = null, IReadOnlyDictionary<object, object>? deferred = null)
    {
        var conflicts = new HashSet<RelevantPatternLifetime>(ReferenceEqualityComparer.Instance);
        var flow = new PatternSuspensions(plan, deferred);
        flow.Visit(graph, (state, step) =>
        {
            if((step is { Kind: FlowStepKind.Evaluate, Node: Expression expression } && TaskResult.Dropped(expression) is not null)
                || (step.Kind == FlowStepKind.Leave && state.Pending.Contains(step.Node))
                || loweredAwait?.Invoke(step) == true)
            {
                conflicts.UnionWith(state.Active.Where(lifetime => RefStructs.Is(lifetime.Site.Binding.Type)));
            }

            if(flow.AwaitsExit(state, step))
            {
                conflicts.UnionWith(state.Active.Where(lifetime => RefStructs.Is(lifetime.Site.Binding.Type)
                    && flow.SurvivesCleanupAwait(state, step, lifetime)));
            }
        });
        return conflicts;
    }

    public static HashSet<FlowStep> AwaitingExits(FlowGraph graph, LifetimePlan plan)
    {
        var exits = new HashSet<FlowStep>();
        var flow = new PatternSuspensions(plan, deferred: null);
        flow.Visit(graph, (state, step) =>
        {
            if(flow.AwaitsExit(state, step))
            {
                _ = exits.Add(step);
            }
        });
        return exits;
    }

    private bool AwaitsExit(State state, FlowStep step)
    {
        if(CompletesDeferredTask(step) && state.DeferredTasks.Contains(step.SelectionTarget!))
        {
            return true;
        }

        if(step is { Kind: FlowStepKind.EndSelection, Node: SwitchExpression selection })
        {
            return state.DeferredTasks.Contains(selection);
        }

        return step.Kind == FlowStepKind.End &&
            state.Active.Any(lifetime => Ends(step, lifetime) && TaskResult.Awaits(lifetime.Site.Binding.Type) && !DefersRelease(step, lifetime));
    }

    private bool SurvivesCleanupAwait(State state, FlowStep step, RelevantPatternLifetime lifetime)
    {
        if(step.Kind != FlowStepKind.End || !Ends(step, lifetime) || DefersRelease(step, lifetime))
        {
            return true;
        }

        return plan.Bound(step.Node).SkipWhile(candidate => !ReferenceEquals(candidate, lifetime)).Skip(1)
            .OfType<RelevantPatternLifetime>().Any(candidate => state.Active.Contains(candidate) &&
                TaskResult.Awaits(candidate.Site.Binding.Type) && !DefersRelease(step, candidate));
    }

    private static bool CompletesDeferredTask(FlowStep step)
    {
        return step.Kind == FlowStepKind.Select ||
            (step is { Kind: FlowStepKind.Match, SelectionTarget: { } choice, Node: SwitchArm arm } &&
                PatternBindings.IndependentFallback(choice, arm));
    }

    private static bool DefersRelease(FlowStep step, RelevantPatternLifetime lifetime)
    {
        return step is { RejectedGuard: true, Node: SwitchArm arm, SelectionTarget: { } selection }
            && ReferenceEquals(lifetime.Site.Test, arm) && PatternBindings.TestsSwitchResultAfter(selection, arm);
    }

    private void Visit(FlowGraph graph, Action<State, FlowStep> inspect)
    {
        var entry = new State(ImmutableHashSet.Create<RelevantPatternLifetime>(ReferenceEqualityComparer.Instance),
            ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance),
            ImmutableHashSet.Create<SwitchExpression>(ReferenceEqualityComparer.Instance));
        FlowSolution<State>.Solve(graph, this, entry).Replay(inspect);

        foreach(var nested in graph.Nested.Values)
        {
            Visit(nested, inspect);
        }
    }

    public State Join(State left, State right)
    {
        return new State(left.Active.Union(right.Active), left.Pending.Union(right.Pending), left.DeferredTasks.Union(right.DeferredTasks));
    }

    public bool Same(State left, State right)
    {
        return left.Active.SetEquals(right.Active) && left.Pending.SetEquals(right.Pending) && left.DeferredTasks.SetEquals(right.DeferredTasks);
    }

    public State Transfer(State state, FlowStep step)
    {
        if(step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.End
            && deferred?.TryGetValue(step.Node, out var scope) == true)
        {
            state = state with { Pending = state.Pending.Add(scope) };
        }

        if(step.Kind == FlowStepKind.Leave)
        {
            return state with { Pending = state.Pending.Remove(step.Node) };
        }

        if(step.Kind == FlowStepKind.End)
        {
            var ending = state.Active.Where(lifetime => Ends(step, lifetime)).ToArray();
            var deferredTasks = ending.Any(lifetime => TaskResult.Awaits(lifetime.Site.Binding.Type) && DefersRelease(step, lifetime))
                ? state.DeferredTasks.Add(step.SelectionTarget!) : state.DeferredTasks;
            return state with { Active = state.Active.Except(ending), DeferredTasks = deferredTasks };
        }

        if(plan.BindingAt(step.Node) is RelevantPatternLifetime lifetime
            && (step.Kind == FlowStepKind.Match
                || (step is { Kind: FlowStepKind.Assume, Node: IsPatternExpression test } && PatternBindings.Matches(test, lifetime.Site, step.Holds))))
        {
            var deferredTasks = step.SelectionTarget is { } selection ? state.DeferredTasks.Remove(selection) : state.DeferredTasks;
            return state with { Active = state.Active.Add(lifetime), DeferredTasks = deferredTasks };
        }

        if(CompletesDeferredTask(step) && step.SelectionTarget is { } selected)
        {
            return state with { DeferredTasks = state.DeferredTasks.Remove(selected) };
        }

        if(step is { Kind: FlowStepKind.EndSelection, Node: SwitchExpression ended })
        {
            return state with { DeferredTasks = state.DeferredTasks.Remove(ended) };
        }

        return state;
    }

    private bool Ends(FlowStep step, RelevantPatternLifetime lifetime)
    {
        return ReferenceEquals(step.Node, lifetime.Site.Scope)
            && (step.Holds || step.Node is not IfStatement { ElseBranch: not null } || plan.EndsOnFailure(lifetime));
    }

    public readonly record struct State(ImmutableHashSet<RelevantPatternLifetime> Active, ImmutableHashSet<object> Pending,
        ImmutableHashSet<SwitchExpression> DeferredTasks);
}
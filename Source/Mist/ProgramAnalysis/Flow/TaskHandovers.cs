using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal enum Handover
{
    Returned,
    Stored,
}

/// <summary>
/// Where a body hands on the task a parameter passes it, and whether every path does. A place is each mention of the
/// parameter that puts its task in a new holder, so it is reached exactly when the task is handed on. A mention an early
/// return can still abandon, because a later operand propagates a failure, is no such place: its task stays the caller's.
/// </summary>
internal sealed class TaskHandovers : IFlowLattice<TaskHandovers.Path>
{
    private readonly FlowGraphs flowGraphs;

    private readonly Method method;
    private readonly Block body;
    private readonly List<object> chained;
    private readonly List<object> nodes;
    private readonly Dictionary<Expression, Handover> places = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> settled = new(ReferenceEqualityComparer.Instance);
    private readonly List<(Expression Leaf, object Call, TaskReceiver Receiver)> passes = [];
    private readonly bool isReadHere;
    private readonly bool mayHandOnHere;

    public TaskHandovers(FlowGraphs flowGraphs, Method method, Block body, Parameter parameter)
    {
        this.flowGraphs = flowGraphs;
        this.method = method;
        this.body = body;
        Parameter = parameter;
        var chain = method is Constructor constructor ? ChainCalls.Of(constructor) : null;
        var mentions = new List<TaskUse>();
        chained = chain is null ? [] : Inspect(chain, mentions);
        nodes = [.. chained, .. Inspect(body, mentions)];
        foreach(var use in mentions)
        {
            Collect(use, ref isReadHere, ref mayHandOnHere);
        }

        isReadHere |= mentions.Exists(use => !settled.Contains(use.Value));
    }

    internal readonly record struct Path(bool IsHanded, bool IsReplaced);

    public Parameter Parameter { get; }

    public IReadOnlyDictionary<Expression, Handover> Places => places;

    public IEnumerable<TaskReceiver> Receivers => passes.Select(pass => pass.Receiver);

    public HandoverJudgment Judgment { get; private set; }

    public static IEnumerable<KeyValuePair<Expression, Handover>> RecordedIn(FlowGraphs flowGraphs, Method method)
    {
        return method.Body is not { } body ? [] : method.ParametersList
            .Where((parameter, slot) => !parameter.Modifier.IsRef && MayBeTask(parameter.Type)
                && (parameter.Type is not TypeParameter || flowGraphs.MayBeTask(PassedTasks.Source(method).ParametersList[slot])))
            .Select(parameter => new TaskHandovers(flowGraphs, method, body, parameter).Resolve(receiver => flowGraphs.Handovers.Of(flowGraphs, receiver)))
            .Where(handovers => !handovers.Judgment.IsHandedOn).SelectMany(handovers => handovers.Places);
    }

    public TaskHandovers Resolve(Func<TaskReceiver, HandoverJudgment> judge)
    {
        var (isRead, mayHandOn) = (isReadHere, mayHandOnHere);
        foreach(var (leaf, call, receiver) in passes)
        {
            var judgment = judge(receiver);
            mayHandOn |= judgment.MayHandOn;
            isRead |= judgment.Held is HeldTask.Read;
            if(judgment.IsHandedOn)
            {
                Place(leaf, call, HandoverOf(call));
            }
        }

        var onEveryPath = places.Count > 0 && IsHandedOnEveryPath();
        Judgment = new HandoverJudgment(onEveryPath, mayHandOn, !onEveryPath && (isRead || !PassedTasks.IsOnlyBody(method)));
        return this;
    }

    private bool IsHandedOnEveryPath()
    {
        var isHanded = chained.OfType<Expression>().Any(places.ContainsKey) && !chained.Exists(node => node is SwitchExpression or CoalesceExpression);
        var solution = FlowSolution<Path>.Solve(flowGraphs.GraphOf(body), this, new Path(isHanded, IsReplaced: false));
        return !solution.ReachesExit || solution.AtExit.IsHanded;
    }

    public Path Join(Path left, Path right)
    {
        return new Path(left.IsHanded && right.IsHanded, left.IsReplaced || right.IsReplaced);
    }

    public bool Same(Path left, Path right)
    {
        return left == right;
    }

    public Path Transfer(Path state, FlowStep step)
    {
        return step.Kind is not FlowStepKind.Evaluate ? state
            : step.Node is Expression place && places.ContainsKey(place) ? state with { IsHanded = state.IsHanded || !state.IsReplaced }
            : SourceWrite.Assignment(step.Node) is { Coalescing: false } assignment && TaskHolders.Names(assignment.Target, Parameter) ? state with { IsReplaced = true }
            : state;
    }

    public static bool MayBeTask(IMistType type)
    {
        return TaskHolders.IsTaskReference(type) || (type is TypeParameter element && !element.ConstraintsList.Exists(constraint =>
            constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Linear }));
    }

    private List<object> Inspect(object root, List<TaskUse> mentions)
    {
        var visited = new List<object>();
        var parents = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach(var (node, _) in BodyWalker.DescendantsAndSelf<object?>(root, null, enter))
        {
            visited.Add(node);
            if(node is Expression leaf && TaskHolders.Names(leaf, Parameter))
            {
                mentions.Add(TaskUse.Of(leaf, parents.GetValueOrDefault));
            }
        }

        return visited;

        object enter(object node, object? parent)
        {
            if(parent is not null)
            {
                parents[node] = parent;
            }

            return node;
        }
    }

    private static Handover? Stored(TaskUse use)
    {
        return use switch
        {
            { Role: TaskRole.Return or TaskRole.LambdaResult } => Handover.Returned,
            { Role: TaskRole.LocalWrite, Local: { IsRef: true } or { Parameter.Modifier.IsRef: true } } => Handover.Returned,
            { Role: TaskRole.Store or TaskRole.EntryArgument } => Handover.Stored,
            _ => null,
        };
    }

    private void Collect(TaskUse use, ref bool isRead, ref bool mayHandOn)
    {
        var leaf = use.Value;
        var carried = use.Carried;
        if(Stored(carried) is { } kind && carried.Site is { } site)
        {
            mayHandOn = true;
            _ = settled.Add(leaf);
            Place(leaf, site, kind);
            return;
        }

        if(use.Selected is not { Role: TaskRole.Argument, Site: { } call, Value: var argument })
        {
            return;
        }

        foreach(var (index, input) in PassedTasks.ArgumentsOf(call).Index())
        {
            if(!ReferenceEquals(input, argument))
            {
                continue;
            }

            _ = settled.Add(leaf);
            var ((held, isHanded), receiver) = PassedTasks.Taken(call, index);
            if(receiver is { } passedTo)
            {
                passes.Add((leaf, call, passedTo));
                continue;
            }

            mayHandOn |= isHanded;
            isRead |= held is not (HeldTask.Unread or HeldTask.HandedOn);
            if(held is HeldTask.HandedOn)
            {
                Place(leaf, call, HandoverOf(call));
            }
        }
    }

    private static Handover HandoverOf(object call)
    {
        return call is NewExpression || (call is InvocationExpression invocation && OptionalUnion.IsVoid(invocation.Type)) ? Handover.Stored : Handover.Returned;
    }

    private void Place(Expression leaf, object holder, Handover handover)
    {
        var evaluated = handover is Handover.Stored ? BodyWalker.DescendantsAndSelf(holder) : nodes;
        if(!evaluated.SkipWhile(node => !ReferenceEquals(node, leaf)).TakeWhile(node => node is not Statement).Any(node => node is ResultPropagationExpression))
        {
            places[leaf] = handover;
        }
    }
}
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
    private readonly Parameter parameter;
    private readonly Dictionary<Expression, Handover> places = new(ReferenceEqualityComparer.Instance);

    private TaskHandovers(Parameter parameter, IReadOnlyList<object> nodes)
    {
        this.parameter = parameter;
        Nodes = nodes;
    }

    internal readonly record struct Path(bool IsHanded, bool IsReplaced);

    public IReadOnlyList<object> Nodes { get; }

    public IReadOnlyDictionary<Expression, Handover> Places => places;

    public HashSet<object> Settled { get; } = new(ReferenceEqualityComparer.Instance);

    public bool IsRead { get; private set; }

    public bool MayHandOn { get; private set; }

    public bool OnEveryPath { get; private set; }

    public static IEnumerable<KeyValuePair<Expression, Handover>> RecordedIn(Method method)
    {
        return method.Body is not { } body ? [] : method.ParametersList
            .Where((parameter, slot) => !parameter.Modifier.IsRef && MayBeTask(parameter.Type)
                && (parameter.Type is not TypeParameter || FlowGraphs.Shared.MayBeTask(PassedTasks.Source(method).ParametersList[slot])))
            .Select(parameter => Of(method, body, parameter, new HashSet<object>(ReferenceEqualityComparer.Instance) { parameter }))
            .Where(handovers => !handovers.OnEveryPath).SelectMany(handovers => handovers.Places);
    }

    public static TaskHandovers Of(Method method, Block body, Parameter parameter, HashSet<object> visited)
    {
        var chain = method is Constructor constructor ? ChainCalls.Of(constructor) : null;
        var chained = chain is null ? [] : BodyWalker.DescendantsAndSelf(chain).ToList();
        var handovers = new TaskHandovers(parameter, [.. chained, .. BodyWalker.DescendantsAndSelf(body)]);
        foreach(var node in handovers.Nodes)
        {
            handovers.Collect(node, visited);
        }

        if(handovers.places.Count > 0)
        {
            var isHanded = chained.OfType<Expression>().Any(handovers.places.ContainsKey) && !chained.Exists(node => node is SwitchExpression or CoalesceExpression);
            var solution = FlowSolution<Path>.Solve(FlowGraphs.Shared.GraphOf(body), handovers, new Path(isHanded, IsReplaced: false));
            handovers.OnEveryPath = !solution.ReachesExit || solution.AtExit.IsHanded;
        }

        return handovers;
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
            : step.Node is AssignmentExpression { IsCoalescing: false } assignment && TaskHolders.Names(assignment.Target, parameter) ? state with { IsReplaced = true }
            : state;
    }

    public static bool MayBeTask(IMistType type)
    {
        return TaskHolders.IsTaskReference(type) || (type is TypeParameter element && !element.ConstraintsList.Exists(constraint =>
            constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Linear }));
    }

    private void Collect(object node, HashSet<object> visited)
    {
        foreach(var (value, handover) in Stored(node))
        {
            foreach(var leaf in Carried(value).Where(leaf => TaskHolders.Names(leaf, parameter)))
            {
                Place(leaf, node, handover);
            }
        }

        var arguments = PassedTasks.ArgumentsOf(node);
        for(var i = 0; i < arguments.Count; i++)
        {
            foreach(var leaf in Operands.Selected(arguments[i]).Where(leaf => TaskHolders.Names(leaf, parameter)))
            {
                var (held, mayHandOn) = PassedTasks.Judged(node, i, visited);
                if(held is HeldTask.HandedOn)
                {
                    Place(leaf, node, node is NewExpression || (node is InvocationExpression call && OptionalUnion.IsVoid(call.Type)) ? Handover.Stored : Handover.Returned);
                    continue;
                }

                _ = Settled.Add(leaf);
                MayHandOn |= mayHandOn;
                IsRead |= held is not HeldTask.Unread;
            }
        }
    }

    private void Place(Expression leaf, object holder, Handover handover)
    {
        MayHandOn = true;
        _ = Settled.Add(leaf);
        var evaluated = handover is Handover.Stored ? BodyWalker.DescendantsAndSelf(holder) : Nodes;
        if(!evaluated.SkipWhile(node => !ReferenceEquals(node, leaf)).TakeWhile(node => node is not Statement).Any(node => node is ResultPropagationExpression))
        {
            places[leaf] = handover;
        }
    }

    private static IEnumerable<(Expression Value, Handover Handover)> Stored(object node)
    {
        return node switch
        {
            ReturnStatement { Value: { } returned } => [(returned, Handover.Returned)],
            LambdaExpression { Result: { } result } => [(result, Handover.Returned)],
            AssignmentExpression { Target: LocalReferenceExpression { Local: { IsRef: false, Parameter: null or { Modifier.IsRef: false } } } } => [],
            AssignmentExpression assignment => [(assignment.Value, assignment.Target is LocalReferenceExpression ? Handover.Returned : Handover.Stored)],
            ReplaceExpression replace => [(replace.Value, Handover.Stored)],
            NewExpression creation => creation.Initializer.Select(entry => (entry.Value, Handover.Stored)),
            _ => [],
        };
    }

    private static IEnumerable<Expression> Carried(Expression value)
    {
        return Operands.SelectedPayloads(value).Select(Operands.Unwrapped).SelectMany(leaf => leaf switch
        {
            TupleLiteralExpression tuple => tuple.Elements.SelectMany(Carried),
            ArrayLiteralExpression literal => literal.Elements.SelectMany(Carried),
            _ => [leaf],
        });
    }
}
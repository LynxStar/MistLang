using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The holders whose scope awaits the task they hold at its end (structured-concurrency 7.4), rather than the task one
/// initializer gave them. A path that hands the task on, or returns it, leaves nothing owed until another is stored. A task
/// something may have read is owed only while it runs, because its reader saw its fault. A task passed in stays its caller's
/// (7.7), so a parameter owes only one the body stores in it, and a linear one is the body's from its entry (drop-semantics 9.6).
/// </summary>
internal static class TaskHolders
{
    public static HeldTask? Following(FlowGraphs flowGraphs, LocalDeclarationStatement declaration, object scope)
    {
        var local = declaration.Local;
        if(!Holds(flowGraphs, local) || (declaration.Initializer is null && !IsAssigned(local, scope)))
        {
            return null;
        }

        return declaration.Initializer is not { } initializer ? Reading(flowGraphs, local, local.Type, scope)
            : IsPassedOn(flowGraphs, local, scope) || (IsAssigned(local, scope) && IsHandedOn(flowGraphs, local, scope)) ? Reading(flowGraphs, local, local.Type, scope, IsStarted(initializer))
            : null;
    }

    public static HeldTask? Following(FlowGraphs flowGraphs, LocalVariable target, Expression element, object scope)
    {
        return Holds(flowGraphs, target) ? Reading(flowGraphs, target, target.Type, scope, IsStarted(element)) : null;
    }

    public static HeldTask? Following(FlowGraphs flowGraphs, Parameter parameter, object body)
    {
        return parameter.Modifier is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) }
            && TaskResult.IsTask(OptionalUnion.InnerType(parameter.Type) ?? parameter.Type) && (HoldsValueTask(parameter.Type) || IsAssigned(parameter, body))
                ? Reading(flowGraphs, parameter, parameter.Type, body) : null;
    }

    public static Holding EntryOf(Parameter parameter)
    {
        return HoldsValueTask(parameter.Type) ? Holding.Owned : Holding.Unowned;
    }

    public static bool HoldsFromDeclaration(LocalVariable local)
    {
        return TaskResult.Awaits(local.Type) && !HoldsValueTask(local.Type);
    }

    public static bool HoldsValueTask(IMistType type)
    {
        return TaskResult.IsValueTask(type) || (UnionMembers.Of(type) is { } members && members.Any(HoldsValueTask));
    }

    public static bool IsStarted(Expression value)
    {
        return Operands.Selected(value).All(leaf => leaf is AsyncExpression or AsyncBlockExpression || EndedValues.IsTemporary(leaf));
    }

    public static IEnumerable<(LocalVariable Target, Expression Element)> Elements(TupleDeconstructionStatement deconstruction)
    {
        return Operands.Unwrapped(deconstruction.Initializer) is TupleLiteralExpression tuple && tuple.Elements.Count == deconstruction.Targets.Count
            ? deconstruction.Targets.Zip(tuple.Elements) : [];
    }

    public static bool Names(object node, object holder)
    {
        return node is LocalReferenceExpression { Local: var local } && (ReferenceEquals(local, holder) || (holder is Parameter && ReferenceEquals(local.Parameter, holder)));
    }

    public static IEnumerable<object> NamedBy(Expression argument)
    {
        return argument is not LocalReferenceExpression { Local: var local } ? [argument]
            : local.Parameter is { } parameter ? [argument, local, parameter] : [argument, local];
    }

    public static bool IsTaskReference(IMistType type)
    {
        return TaskResult.IsTask(OptionalUnion.InnerType(type) ?? type) && !HoldsValueTask(type);
    }

    public static IEnumerable<Expression> LentAt(object node, object holder)
    {
        var (arguments, parameters) = node switch
        {
            InvocationExpression call => (call.Arguments, call.Parameters),
            NewExpression { Constructor: { } constructor } creation => (creation.Arguments, constructor.ParametersList),
            _ => ([], null),
        };
        return arguments.Where((argument, index) => Names(argument, holder)
            && parameters is not null && index < parameters.Count && parameters[index].Modifier.Direction is ByRefDirection.Ref);
    }

    private static HeldTask? Reading(FlowGraphs flowGraphs, object holder, IMistType type, object scope, bool started = true)
    {
        if(started && !MayBeRead(flowGraphs, holder, scope))
        {
            return HeldTask.Unread;
        }

        if(HoldsValueTask(type))
        {
            return null;
        }

        var last = ReplacedTasks.AtEnd(flowGraphs, holder, scope);
        return last is HeldTask.Watched || (last is HeldTask.Unread && started && !MayBeRead(flowGraphs, holder, scope, exceptPassed: true)) ? last : HeldTask.Read;
    }

    private static bool Holds(FlowGraphs flowGraphs, LocalVariable local)
    {
        return !local.IsRef && TaskResult.Awaits(local.Type) && !LocalLifetimes.IsTracked(flowGraphs, local.Type);
    }

    private static bool IsAssigned(object holder, object scope)
    {
        return BodyWalker.DescendantsAndSelf(scope).Any(node => node is AssignmentExpression assignment && Names(assignment.Target, holder));
    }

    private static bool IsHandedOn(FlowGraphs flowGraphs, LocalVariable local, object scope)
    {
        return PurityJudge.ScopeNodes(scope).SelectMany(node => RelevantHandoffs.Of(flowGraphs, node)).Any(handoff => Names(handoff.Operands[handoff.Index], local));
    }

    private static bool IsPassedOn(FlowGraphs flowGraphs, LocalVariable local, object scope)
    {
        return PurityJudge.ScopeNodes(scope).Any(node => PassedTasks.PassedBy(flowGraphs, node).Any(passed => (passed.Held is not HeldTask.Unread || passed.MayHandOn) && Names(passed.Argument, local))
            || (node is ReturnStatement or InvocationExpression or NewExpression && TaskResult.Dropped((node as Expression)!) is null
                && RelevantHandoffs.Of(flowGraphs, node).Any(handoff => Names(handoff.Operands[handoff.Index], local))));
    }

    private static bool MayBeRead(FlowGraphs flowGraphs, object holder, object scope, bool exceptPassed = false)
    {
        var settled = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var node in PurityJudge.ScopeNodes(scope))
        {
            if(node is AssignmentExpression { IsCoalescing: false } assignment && IsStarted(assignment.Value))
            {
                _ = settled.Add(assignment.Target);
            }

            if(node is Expression expression && TaskResult.Dropped(expression) is { } dropped)
            {
                _ = settled.Add(dropped);
            }

            foreach(var (operands, index) in RelevantHandoffs.Of(flowGraphs, node))
            {
                _ = settled.Add(Operands.Unwrapped(operands[index]));
            }

            settled.UnionWith(PassedTasks.PassedBy(flowGraphs, node).Where(passed => exceptPassed || passed.Held is HeldTask.Unread).Select(passed => passed.Argument));
        }

        return BodyWalker.DescendantsAndSelf(scope).Any(node => Names(node, holder) && !settled.Contains(node));
    }
}
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct PassedTask(Expression Argument, HeldTask Held, bool MayHandOn);

/// <summary>
/// What a call leaves its caller owing for a task it is passed by value. The task stays its caller's
/// (structured-concurrency 7.7), so the caller's scope awaits it: in full where the callee never reads it, only while it
/// runs where the callee may have seen its fault, and without its fault where a call that is still running may yet see it.
/// A callee that stores the task or returns it hands it on instead, because the new holder then owes it and may outlive
/// the caller's scope. One that does so on only some of its paths leaves the caller owing the rest, so it records each
/// hand-off as it makes it (<see cref="TaskHandovers"/>) and the caller awaits what no path took. A linear task is its
/// callee's unless it is lent. A field or property is released in full, so one whose task a callee may have read is
/// handed on too.
/// </summary>
internal static class PassedTasks
{
    public static bool Keeps(object node, int index)
    {
        return Of(node, index) switch
        {
            HeldTask.Unread when !MayHandOn(node, index) => true,
            HeldTask.Unread or HeldTask.Read or HeldTask.Watched => Operands.Unwrapped(ArgumentsOf(node)[index]) is LocalReferenceExpression,
            _ => false,
        };
    }

    public static HeldTask Of(object node, int index)
    {
        var held = Judged(node, index).Held;
        return held is HeldTask.Read && node is InvocationExpression call && TaskResult.Awaits(call.Type) ? HeldTask.Watched : held;
    }

    public static bool MayHandOn(object node, int index)
    {
        return Judged(node, index).MayHandOn;
    }

    public static IEnumerable<PassedTask> PassedBy(object node)
    {
        var arguments = ArgumentsOf(node);
        for(var i = 0; i < arguments.Count; i++)
        {
            if(Of(node, i) is (HeldTask.Unread or HeldTask.Read or HeldTask.Watched) and var held)
            {
                foreach(var leaf in Operands.Selected(arguments[i]).Where(leaf => TaskResult.IsTask(OptionalUnion.InnerType(leaf.Type) ?? leaf.Type)))
                {
                    yield return new PassedTask(leaf, held, MayHandOn(node, i));
                }
            }
        }
    }

    public static IEnumerable<PassedTask> PassedIn(IEnumerable<object> scope)
    {
        var nodes = scope.ToList();
        var awaited = nodes.OfType<Expression>().Select(TaskResult.Dropped).OfType<Expression>().Select(Operands.Unwrapped).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var lifted = nodes.OfType<AsyncExpression>().Where(lift => lift.IsLift).Select(lift => Operands.Unwrapped(lift.Operand)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return nodes.SelectMany(node => PassedBy(node).Select(passed => passed with
        {
            Held = passed.Held switch
            {
                HeldTask.Watched when awaited.Contains(node) => HeldTask.Read,
                HeldTask.Read when lifted.Contains(node) => HeldTask.Watched,
                var held => held,
            },
        }));
    }

    public static IEnumerable<PassedTask> StartedFor(object node)
    {
        return PassedBy(node).Where(passed => IsStarted(passed.Argument));
    }

    public static bool IsStarted(Expression argument)
    {
        return argument is AsyncExpression or AsyncBlockExpression || EndedValues.IsTemporary(argument);
    }

    private static (HeldTask Held, bool MayHandOn) Judged(object node, int index)
    {
        return Judged(node, index, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    internal static (HeldTask Held, bool MayHandOn) Judged(object node, int index, HashSet<object> visited)
    {
        var tasks = Operands.Selected(ArgumentsOf(node)[index]).Where(leaf => TaskResult.IsTask(OptionalUnion.InnerType(leaf.Type) ?? leaf.Type)).ToList();
        if(tasks.Count == 0)
        {
            return (HeldTask.Nothing, false);
        }

        var isLinear = tasks.Exists(leaf => TaskHolders.HoldsValueTask(leaf.Type));
        if(ReceiverOf(node, index) is not var (callee, parameter))
        {
            return (isLinear ? HeldTask.Nothing : HeldTask.Read, false);
        }

        if(isLinear || parameter.Modifier.IsRef)
        {
            return (parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen } ? HeldTask.Unread : HeldTask.Nothing, false);
        }

        if(callee.Body is not { } body)
        {
            return parameter.Type is TypeParameter element && callee.DeclaringType?.TypeParametersList.Contains(element) == true ? (HeldTask.HandedOn, true) : (HeldTask.Read, false);
        }

        if(!visited.Add(parameter))
        {
            return (IsOnlyBody(callee) ? HeldTask.Unread : HeldTask.Read, false);
        }

        try
        {
            var (held, mayHandOn) = Within(callee, body, parameter, visited);
            return (held is HeldTask.Unread && !IsOnlyBody(callee) ? HeldTask.Read : held, mayHandOn);
        }
        finally
        {
            _ = visited.Remove(parameter);
        }
    }

    private static (HeldTask Held, bool MayHandOn) Within(Method callee, Block body, Parameter parameter, HashSet<object> visited)
    {
        var handovers = TaskHandovers.Of(callee, body, parameter, visited);
        if(handovers.OnEveryPath)
        {
            return (HeldTask.HandedOn, true);
        }

        var isRead = handovers.IsRead || handovers.Nodes.Any(node => TaskHolders.Names(node, parameter) && !handovers.Settled.Contains(node));
        return (isRead ? HeldTask.Read : HeldTask.Unread, handovers.MayHandOn);
    }

    private static bool IsOnlyBody(Method callee)
    {
        return callee.Modifiers.IsStatic || callee.DeclaringType is not AbstractType;
    }

    internal static Method Source(Method method)
    {
        while(method.SourceDeclaration is { } source)
        {
            method = source;
        }

        return method;
    }

    internal static (Method Callee, Parameter Parameter)? ReceiverOf(object node, int index)
    {
        var called = node switch
        {
            InvocationExpression call => call.Method,
            NewExpression creation => creation.Constructor,
            _ => null,
        };
        return called is not null && Source(called) is var callee && ValuePack.SlotOf(callee.ParametersList, ArgumentsOf(node).Count, index) is var slot
            && slot < callee.ParametersList.Count ? (callee, callee.ParametersList[slot]) : null;
    }

    internal static IReadOnlyList<Expression> ArgumentsOf(object node)
    {
        return node switch
        {
            InvocationExpression call => call.Arguments,
            NewExpression creation => creation.Arguments,
            _ => [],
        };
    }
}
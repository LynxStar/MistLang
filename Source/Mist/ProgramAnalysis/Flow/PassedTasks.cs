using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    public static bool Keeps(FlowGraphs flowGraphs, object node, int index)
    {
        return Of(flowGraphs, node, index) switch
        {
            HeldTask.Unread when !MayHandOn(flowGraphs, node, index) => true,
            HeldTask.Unread or HeldTask.Read or HeldTask.Watched => Operands.Unwrapped(ArgumentsOf(node)[index]) is LocalReferenceExpression,
            _ => false,
        };
    }

    public static HeldTask Of(FlowGraphs flowGraphs, object node, int index)
    {
        var held = Judged(flowGraphs, node, index).Held;
        return held is HeldTask.Read && node is InvocationExpression call && TaskResult.Awaits(call.Type) ? HeldTask.Watched : held;
    }

    public static bool MayHandOn(FlowGraphs flowGraphs, object node, int index)
    {
        return Judged(flowGraphs, node, index).MayHandOn;
    }

    public static IEnumerable<PassedTask> PassedBy(FlowGraphs flowGraphs, object node)
    {
        var arguments = ArgumentsOf(node);
        for(var i = 0; i < arguments.Count; i++)
        {
            if(Of(flowGraphs, node, i) is (HeldTask.Unread or HeldTask.Read or HeldTask.Watched) and var held)
            {
                foreach(var leaf in Operands.Selected(arguments[i]).Where(leaf => TaskResult.IsTask(OptionalUnion.InnerType(leaf.Type) ?? leaf.Type)))
                {
                    yield return new PassedTask(leaf, held, MayHandOn(flowGraphs, node, i));
                }
            }
        }
    }

    public static IEnumerable<PassedTask> PassedIn(FlowGraphs flowGraphs, IEnumerable<object> scope)
    {
        var nodes = scope.ToList();
        var awaited = nodes.OfType<Expression>().Select(TaskResult.Dropped).OfType<Expression>().Select(Operands.Unwrapped).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var lifted = nodes.OfType<AsyncExpression>().Where(lift => lift.IsLift).Select(lift => Operands.Unwrapped(lift.Operand)).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        return nodes.SelectMany(node => PassedBy(flowGraphs, node).Select(passed => passed with
        {
            Held = passed.Held switch
            {
                HeldTask.Watched when awaited.Contains(node) => HeldTask.Read,
                HeldTask.Read when lifted.Contains(node) => HeldTask.Watched,
                var held => held,
            },
        }));
    }

    public static IEnumerable<PassedTask> StartedFor(FlowGraphs flowGraphs, object node)
    {
        return PassedBy(flowGraphs, node).Where(passed => IsStarted(passed.Argument));
    }

    public static bool IsStarted(Expression argument)
    {
        return argument is AsyncExpression or AsyncBlockExpression || EndedValues.IsTemporary(argument);
    }

    private static (HeldTask Held, bool MayHandOn) Judged(FlowGraphs flowGraphs, object node, int index)
    {
        var (known, receiver) = Taken(node, index);
        if(receiver is not { } asked)
        {
            return known;
        }

        var judgment = flowGraphs.Handovers.Of(flowGraphs, asked);
        return (judgment.Held, judgment.MayHandOn);
    }

    internal static ((HeldTask Held, bool MayHandOn) Settled, TaskReceiver? Receiver) Taken(object node, int index)
    {
        var tasks = Operands.Selected(ArgumentsOf(node)[index]).Where(leaf => TaskResult.IsTask(OptionalUnion.InnerType(leaf.Type) ?? leaf.Type)).ToList();
        if(tasks.Count == 0)
        {
            return ((HeldTask.Nothing, false), null);
        }

        var isLinear = tasks.Exists(leaf => TaskHolders.HoldsValueTask(leaf.Type));
        if(ReceiverOf(node, index) is not var (callee, parameter))
        {
            return ((isLinear ? HeldTask.Nothing : HeldTask.Read, false), null);
        }

        if(isLinear || parameter.Modifier.IsRef)
        {
            return ((parameter.Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed or OwnershipKind.Frozen } ? HeldTask.Unread : HeldTask.Nothing, false), null);
        }

        return callee.Body is { } body ? (default, new TaskReceiver(callee, body, parameter))
            : (parameter.Type is TypeParameter element && callee.DeclaringType?.TypeParametersList.Contains(element) == true ? (HeldTask.HandedOn, true) : (HeldTask.Read, false), null);
    }

    internal static bool IsOnlyBody(Method callee)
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
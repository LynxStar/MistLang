using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

/// <summary>
/// What a task type produces, shared by the binder and the backend. A task is EXACTLY a construction
/// of Standard's Task or ValueTask over one argument, including the aliases projected for the
/// non-generic CLR task types.
/// </summary>
internal static class TaskResult
{
    public static IMistType? Of(IMistType type)
    {
        return Construction(type) is { TypeArguments.Count: 1 } constructed && IsTaskDefinition(constructed)
            ? constructed.TypeArguments[0]
            : null
            ;
    }

    public static bool IsTask(IMistType type)
    {
        return Of(type) is not null;
    }

    public static bool Awaits(IMistType type)
    {
        return IsTask(type) || (UnionMembers.Of(type) is { } members && members.Any(Awaits));
    }

    public static bool IsValueTask(IMistType type)
    {
        return Construction(type) is { TypeArguments.Count: 1 } constructed
            && string.Equals(constructed.Definition.FullyQualifiedName, WellKnownTypes.ValueTaskGeneric.FullyQualifiedName, StringComparison.Ordinal);
    }

    /// <summary>
    /// The <c>Drop()</c> Standard declares on Task and ValueTask, which <c>await</c> is sugar for
    /// (drop-semantics Req 7.5): the binder binds an await to it, and a backend spells a call to it
    /// however its target completes a task.
    /// </summary>
    public static bool IsDrop(Method method)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsIntrinsic: true, DeclaringType: { } declaring }
            && (string.Equals(declaring.FullyQualifiedName, WellKnownTypes.TaskGeneric.FullyQualifiedName, StringComparison.Ordinal)
                || string.Equals(declaring.FullyQualifiedName, WellKnownTypes.ValueTaskGeneric.FullyQualifiedName, StringComparison.Ordinal));
    }

    public static Expression? Dropped(Expression expression)
    {
        return expression is InvocationExpression { Method: { } method, Receiver: MemberAccessExpression access } && IsDrop(method)
            ? access.Receiver
            : null;
    }

    private static ConstructedType? Construction(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => constructed,
            TypeAlias { AliasedType: ConstructedType aliased } when type.FullyQualifiedName == WellKnownTypes.Task.FullyQualifiedName
                || type.FullyQualifiedName == WellKnownTypes.ValueTask.FullyQualifiedName => aliased,
            _ => null,
        };
    }

    private static bool IsTaskDefinition(ConstructedType constructed)
    {
        var name = constructed.Definition.FullyQualifiedName;

        return string.Equals(name, WellKnownTypes.TaskGeneric.FullyQualifiedName, StringComparison.Ordinal)
            || string.Equals(name, WellKnownTypes.ValueTaskGeneric.FullyQualifiedName, StringComparison.Ordinal)
            ;
    }
}
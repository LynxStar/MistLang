using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel;

/// <summary>
/// A task is EXACTLY a construction of Standard's Task or ValueTask over one argument, never a type that
/// merely resembles one.
/// </summary>
internal static class TaskResult
{
    public static IMistType Yielded(IMistType returnType, bool isAsync)
    {
        return TaskRecognition.Yielded(returnType, isAsync);
    }

    public static IMistType? Of(IMistType type)
    {
        return TaskRecognition.ResultOf(type);
    }

    /// <summary>
    /// The CLR's non-generic Task and ValueTask are projected before Standard's aliases resolve, so a
    /// CLR member's type can still be the alias when a body binds. An alias to a task under any other name stays itself.
    /// </summary>
    public static IMistType Unaliased(IMistType type)
    {
        return TaskRecognition.Unaliased(type);
    }

    public static bool IsTask(IMistType type)
    {
        return TaskRecognition.IsTask(type);
    }

    public static bool Awaits(IMistType type)
    {
        return TaskRecognition.Awaits(type);
    }

    public static bool IsValueTask(IMistType type)
    {
        return TaskRecognition.IsValueTask(type);
    }

    /// <summary>
    /// The <c>Drop()</c> Standard declares on Task and ValueTask, which <c>await</c> is sugar for
    /// (drop-semantics Req 7.5): the binder binds an await to it, and a backend spells a call to it
    /// however its target completes a task.
    /// </summary>
    public static bool IsDrop(Method method)
    {
        return method is not null && TaskRecognition.IsDrop(method, method.DeclaringType);
    }

    public static Expression? Dropped(Expression expression)
    {
        return (Expression?)TaskRecognition.Dropped(expression, BoundCalls.Instance);
    }

    private sealed class BoundCalls : ITaskDropFacts
    {
        public static readonly BoundCalls Instance = new();

        public IMethod? Called(IFailureValue expression)
        {
            return (expression as InvocationExpression)?.Method;
        }

        public IMistType? OwnerOf(IMethod method)
        {
            return ((Method)method).DeclaringType;
        }

        public IFailureValue? Callee(IFailureValue call)
        {
            return (call as InvocationExpression)?.Receiver;
        }

        public IFailureValue? AccessedOn(IFailureValue callee)
        {
            return (callee as MemberAccessExpression)?.Receiver;
        }
    }
}
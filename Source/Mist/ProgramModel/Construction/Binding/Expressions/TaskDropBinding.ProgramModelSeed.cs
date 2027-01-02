using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface ITaskDropSteps
{
    IMistType? Target { get; }
    bool IsAsync { get; }
    bool IsOutsideBody { get; }
    bool IsInLambda { get; }
    bool IsConditionalCall(IFailureValue invocation);
    IMistType? OptionalInner(IMistType subject);
    MemberAnswer Resolve(IMistType owner, string name);
    bool HasMethods(LookupResult found);
    IFailureValue Missing();
    IFailureValue Call(IFailureValue held, string name, MemberAnswer answer, IMistType? present, bool isImplicit);
}

internal static class TaskDropBinding
{
    public static IFailureValue Insert(IFailureValue invocation, ITaskDropSteps steps)
    {
        return KeepsTask(steps.IsConditionalCall(invocation), steps) ? invocation : Bind(invocation, true, steps);
    }

    public static IFailureValue Bind(IFailureValue held, bool isImplicit, ITaskDropSteps steps)
    {
        var present = steps.OptionalInner(held.Type);
        var answer = steps.Resolve(TaskRecognition.Unaliased(present ?? held.Type), "Drop");
        return steps.HasMethods(answer.Found) ? steps.Call(held, "Drop", answer, present, isImplicit) : steps.Missing();
    }

    private static bool KeepsTask(bool isConditional, ITaskDropSteps steps)
    {
        if(steps.IsAsync || (isConditional && steps.IsOutsideBody && !steps.IsInLambda))
        {
            return true;
        }

        if(steps.Target is not { } target)
        {
            return false;
        }

        var wanted = isConditional ? steps.OptionalInner(target) ?? target : target;
        return TaskRecognition.IsTask(TaskRecognition.Unaliased(wanted));
    }
}
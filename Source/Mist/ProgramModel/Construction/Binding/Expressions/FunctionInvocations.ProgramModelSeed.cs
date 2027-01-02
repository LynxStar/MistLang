using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IFunctionArguments
{
    int Count { get; }
}

internal interface IFunctionInvocationSteps
{
    IMistType Error { get; }
    bool HoldsError(IMistType slot);
    IFunctionArguments BindUntargeted(TypeResolution? fallback);
    IFunctionArguments BindTargeted(IReadOnlyList<IMistType> targets, IReadOnlyList<bool>? failures);
    IFailureValue Retain(IFunctionArguments arguments, Func<IFailureValue> bind);
    void Refuse(CallRefusal refusal);
    void RefuseArity(IFunctionType function, int count);
    IFailureValue Failed(IFunctionArguments arguments);
    IFailureValue Open(IFunctionArguments arguments);
    IMethod? InvokeOf(IMistType called);
    IReadOnlyList<IFailureValue> Convert(IFunctionArguments arguments, IMethod? invoke, IReadOnlyList<IMistType> targets);
    IMistType CloseResult(IMethod? invoke, IMistType declared);
    bool IsTask(IMistType result);
    IMistType Lift(IMistType result);
    IFailureValue Invoke(
        IFunctionArguments arguments, IReadOnlyList<IFailureValue> converted, IMistType result, IReadOnlyList<IMistType> targets, IMethod? invoke);
    IFailureValue AutoDrop(IFailureValue invocation);
}

internal static class FunctionInvocations
{
    public static IFailureValue Bind(ICallee callee, ICallabilityQueries queries, IFunctionInvocationSteps steps)
    {
        var present = PresentType(callee);
        var called = present ?? callee.Value.Type;
        if(callee.NamedType is null && queries.Shape(called) is IFunctionType function)
        {
            return BindShaped(callee, called, function, present is not null, steps);
        }

        return BindUnshaped(callee, queries, steps);
    }

    private static IMistType? PresentType(ICallee callee)
    {
        if(callee.Access is ICalleeAccess access && access.IsConditional)
        {
            return access.PresentType;
        }

        return null;
    }

    private static IFailureValue BindUnshaped(ICallee callee, ICallabilityQueries queries, IFunctionInvocationSteps steps)
    {
        TypeResolution? fallback = null;
        if(ReferenceEquals(callee.Value.Type, steps.Error) && callee.IsReported)
        {
            fallback = new TypeResolution(callee.Value.Type, true);
        }

        var arguments = steps.BindUntargeted(fallback);
        return steps.Retain(arguments, () => RefuseOrOpen(callee, arguments, queries, steps));
    }

    private static IFailureValue RefuseOrOpen(
        ICallee callee, IFunctionArguments arguments, ICallabilityQueries queries, IFunctionInvocationSteps steps)
    {
        if(CallableValues.RefusalOf(callee, queries) is CallRefusal refusal)
        {
            steps.Refuse(refusal);
            return steps.Failed(arguments);
        }

        return steps.Open(arguments);
    }

    private static IFailureValue BindShaped(
        ICallee callee, IMistType called, IFunctionType function, bool isConditional, IFunctionInvocationSteps steps)
    {
        var targets = function.ParameterTypes;
        var arguments = steps.BindTargeted(targets, FailuresOf(callee, targets, steps));
        if(arguments.Count != targets.Count)
        {
            return steps.Retain(arguments, () => RefuseArity(function, arguments, steps));
        }

        var invoke = steps.InvokeOf(called);
        var converted = steps.Convert(arguments, invoke, targets);
        var result = steps.CloseResult(invoke, function.ReturnType);
        var yieldsTask = steps.IsTask(result);
        if(isConditional)
        {
            result = steps.Lift(result);
        }

        var invocation = steps.Invoke(arguments, converted, result, targets, invoke);
        if(yieldsTask)
        {
            return steps.AutoDrop(invocation);
        }

        return invocation;
    }

    private static IFailureValue RefuseArity(IFunctionType function, IFunctionArguments arguments, IFunctionInvocationSteps steps)
    {
        steps.RefuseArity(function, arguments.Count);
        return steps.Failed(arguments);
    }

    private static IReadOnlyList<bool>? FailuresOf(ICallee callee, IReadOnlyList<IMistType> targets, IFunctionInvocationSteps steps)
    {
        if(!callee.IsReported)
        {
            return null;
        }

        var failures = new List<bool>(targets.Count);
        foreach(var target in targets)
        {
            failures.Add(steps.HoldsError(target));
        }

        return failures;
    }
}
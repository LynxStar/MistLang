using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public enum CallArgumentKind
{
    Value,
    Array,
    Group,
    Tuple,
    Switch,
    Lambda,
    Contextual,
}

internal interface ICallSettlement
{
    int Count { get; }
    int Slots { get; }
    IFailureValue Argument(int index);
    CallArgumentKind Kind(IFailureValue value);
    bool Deferred(IFailureValue value);
    bool IsRef(int index);
    bool Failed(int index);
    IMistType Target(int index);
    IMistType Declared(int index);
    IFunctionType? Shape(IMistType target);
    bool IsError(IMistType entity);
    bool IsTypeParameter(IMistType entity);
    bool PriorFailure();
    bool IsAsync(IFailureValue value);
    IFailureValue Array(IFailureValue value, IMistType? target);
    IFailureValue Error(IFailureValue value);
    IFailureValue Tuple(IFailureValue value, IMistType target, bool failed);
    IFailureValue Enter(IFailureValue value, IMistType target);
    IFailureValue Contextual(IFailureValue value, IMistType target, bool failed);
    IFailureValue Lambda(IFailureValue value, IMistType target, bool failed);
    IFailureValue Parameters(IFailureValue value, IReadOnlyList<IMistType> parameters);
    void InferResult(IFailureValue value);
    void Keep(IFailureValue value);
    void Lend();
    void Groups();
}

internal static class CallSettlement
{
    public static void Settle(ICallSettlement site)
    {
        for(var i = 0; i < site.Count; i++)
        {
            site.Keep(Argument(site, site.Argument(i), i));
        }

        site.Lend();
        site.Groups();
    }

    private static IFailureValue Argument(ICallSettlement site, IFailureValue argument, int index)
    {
        var kind = site.Kind(argument);
        if(kind == CallArgumentKind.Array)
        {
            IMistType? arrayTarget = null;
            if(index < site.Slots && !site.IsRef(index))
            {
                arrayTarget = site.Target(index);
            }

            return site.Array(argument, arrayTarget);
        }

        if(kind == CallArgumentKind.Group
            || (kind != CallArgumentKind.Tuple && kind != CallArgumentKind.Switch && !site.Deferred(argument)))
        {
            return argument;
        }

        if(index >= site.Slots)
        {
            if(kind is CallArgumentKind.Lambda or CallArgumentKind.Contextual)
            {
                return site.Error(argument);
            }

            return argument;
        }

        var target = site.Target(index);
        if(kind == CallArgumentKind.Tuple)
        {
            var settled = argument;
            if(site.Deferred(argument))
            {
                settled = site.Tuple(argument, target, site.Failed(index));
            }

            if(site.IsRef(index))
            {
                return settled;
            }

            return site.Enter(settled, target);
        }

        if(kind == CallArgumentKind.Switch)
        {
            if(site.IsRef(index))
            {
                return argument;
            }

            return site.Enter(argument, target);
        }

        if(kind != CallArgumentKind.Lambda)
        {
            return site.Contextual(argument, target, site.Failed(index));
        }

        var bound = !site.Failed(index) && site.Shape(target) is IFunctionType shape
            && site.IsError(shape.ReturnType) && !site.PriorFailure()
            ? site.Parameters(argument, shape.ParameterTypes)
            : site.Lambda(argument, target, site.Failed(index));
        if(site.IsAsync(bound) && site.Shape(site.Declared(index)) is IFunctionType declared
            && site.IsTypeParameter(declared.ReturnType))
        {
            site.InferResult(bound);
        }

        return bound;
    }
}
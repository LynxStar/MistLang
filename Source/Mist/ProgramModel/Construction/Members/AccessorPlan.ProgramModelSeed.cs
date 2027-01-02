using Mist.Generated;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Members;

internal enum InitRecovery : byte
{
    Keep,
    DropAbstract,
    StaticSetter
}

internal enum AccessorRefusal : byte
{
    None,
    MisplacedPure,
    MisplacedLocal,
    AbstractModifier,
    GetterNotNarrower,
    SetterNotNarrower
}

internal readonly struct AccessorAccess
{
    public Accessibility Access { get; }
    public AccessorRefusal Refusal { get; }

    private AccessorAccess(Accessibility access, AccessorRefusal refusal)
    {
        Access = access;
        Refusal = refusal;
    }

    public static InitRecovery Init(bool isAbstract, bool isStatic)
    {
        if(isAbstract)
        {
            return InitRecovery.DropAbstract;
        }

        if(isStatic)
        {
            return InitRecovery.StaticSetter;
        }

        return InitRecovery.Keep;
    }

    public static Accessibility Written(ModifierNode? modifier)
    {
        if(modifier is PrivateModifierModifierNode)
        {
            return Accessibility.Private;
        }

        if(modifier is ProtectedModifierModifierNode)
        {
            return Accessibility.Protected;
        }

        if(modifier is InternalModifierModifierNode)
        {
            return Accessibility.Internal;
        }

        return Accessibility.Public;
    }

    public static AccessorAccess Decide(ModifierNode? modifier, Accessibility owner, bool coversWritten,
        bool isSetter, bool isAbstract, bool isExtension, bool isQualified)
    {
        if(modifier is null)
        {
            return new AccessorAccess(Accessibility.Public, AccessorRefusal.None);
        }

        if(modifier is PureModifierModifierNode)
        {
            return new AccessorAccess(Accessibility.Public, AccessorRefusal.MisplacedPure);
        }

        if(modifier is LocalModifierModifierNode)
        {
            return new AccessorAccess(Accessibility.Public, AccessorRefusal.MisplacedLocal);
        }

        if(isAbstract)
        {
            return new AccessorAccess(Accessibility.Public, AccessorRefusal.AbstractModifier);
        }

        var written = Written(modifier);
        if(isSetter && isQualified && written == Accessibility.Private)
        {
            return new AccessorAccess(written, AccessorRefusal.None);
        }

        if(!isExtension && written != Accessibility.Public && written != owner && coversWritten)
        {
            return new AccessorAccess(written, AccessorRefusal.None);
        }

        var refusal = AccessorRefusal.GetterNotNarrower;
        if(isSetter)
        {
            refusal = AccessorRefusal.SetterNotNarrower;
        }

        return new AccessorAccess(Accessibility.Public, refusal);
    }
}

internal readonly struct AccessorPromisePlan
{
    public bool ReplacesOwner { get; }
    public bool IsPure { get; }
    public bool IsLocal { get; }
    public bool IsReadonly { get; }
    public bool PureAndLocal { get; }
    public bool LocalRequiresInstance { get; }

    public AccessorPromisePlan(AccessorPromiseNode? promise, bool isStatic, bool typePure, bool typeLocal, bool typeReadonly)
    {
        var stated = promise is not null;
        var explicitLocal = promise is LocalAccessorPromiseAccessorPromiseNode or LocalReadonlyAccessorPromiseAccessorPromiseNode;
        var isPure = promise is PureAccessorPromiseAccessorPromiseNode || (stated && typePure);
        ReplacesOwner = stated;
        IsPure = isPure;
        IsLocal = explicitLocal || (stated && typeLocal && !isPure && !isStatic);
        IsReadonly = isPure || promise is LocalReadonlyAccessorPromiseAccessorPromiseNode || (stated && typeReadonly);
        PureAndLocal = typePure && explicitLocal;
        LocalRequiresInstance = explicitLocal && isStatic;
    }
}
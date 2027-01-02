using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model;

internal interface IParameterAncestry
{
    bool HasPath(ITypeParameter parameter, IClassType ancestor);
}

internal sealed class MemberAdmission
{
    private readonly IParameterAncestry ancestry;

    public MemberAdmission(IParameterAncestry ancestry)
    {
        this.ancestry = ancestry;
    }

    public bool Admits(IMistType? owner, IAssembly? assembly, Accessibility access, IMistType declaring, IMistType? receiver)
    {
        if(access == Accessibility.Public)
        {
            return true;
        }

        if(access == Accessibility.Private)
        {
            return Encloses(declaring, owner);
        }

        if(access == Accessibility.Protected)
        {
            return AdmitsProtected(owner, declaring, receiver);
        }

        return ReferenceEquals(declaring.Assembly, assembly);
    }

    public bool ReceiverRefuses(IMistType? owner, IAssembly? assembly, Accessibility access, IMistType declaring, IMistType? receiver)
    {
        return access == Accessibility.Protected
            && Nominal(receiver) is IMistType nominal
            && Admits(owner, assembly, access, declaring, null)
            && !Admits(owner, assembly, access, declaring, nominal);
    }

    public bool CreationRefuses(IMistType? owner, IAssembly? assembly, Accessibility access, IMistType declaring)
    {
        return access == Accessibility.Protected
            && Admits(owner, assembly, access, declaring, null)
            && !Encloses(declaring, owner);
    }

    private static IMistType? Nominal(IMistType? receiver)
    {
        if(receiver is ITypeAlias alias && alias.AliasedType is IMistType target)
        {
            return Nominal(target);
        }

        if(receiver is IRefinedType refined)
        {
            return Nominal(refined.BaseType);
        }

        if(receiver is IQualifiedType qualified)
        {
            return Nominal(qualified.ReferentType);
        }

        if(receiver is IConcreteType || receiver is ITypeParameter
            || (receiver is IConstructedType constructed && constructed.Definition is IConcreteType))
        {
            return receiver;
        }

        return null;
    }

    private static bool Encloses(IMistType declaring, IMistType? owner)
    {
        var current = owner;
        while(current is IMistType enclosing)
        {
            if(ReferenceEquals(enclosing, declaring))
            {
                return true;
            }

            current = enclosing.DeclaringType;
        }

        return false;
    }

    private bool AdmitsProtected(IMistType? owner, IMistType declaring, IMistType? receiver)
    {
        var current = owner;
        while(current is IMistType enclosing)
        {
            if(ReferenceEquals(enclosing, declaring)
                || (IsOrDerivesFrom(enclosing, declaring)
                    && (receiver is null || IsOrDerivesFrom(receiver, enclosing))))
            {
                return true;
            }

            current = enclosing.DeclaringType;
        }

        return false;
    }

    public bool IsOrDerivesFrom(IMistType receiver, IMistType ancestor)
    {
        if(receiver is ITypeParameter parameter && ancestor is IClassType baseClass)
        {
            return ancestry.HasPath(parameter, baseClass);
        }

        var current = receiver;
        while(current is IMistType reached)
        {
            var definition = reached;
            if(reached is IConstructedType constructed)
            {
                definition = constructed.Definition;
            }

            if(ReferenceEquals(definition, ancestor))
            {
                return true;
            }

            if(definition is IConcreteType concrete)
            {
                current = concrete.BaseType;
            }
            else
            {
                return false;
            }
        }

        return false;
    }
}
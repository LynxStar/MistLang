using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

internal static class MemberAccess
{
    public static bool Admits(
        MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring, IMistType? receiver = null)
    {
        return accessibility switch
        {
            Accessibility.Public => true,
            Accessibility.Private => Encloses(declaring, owner),
            Accessibility.Protected => AdmitsProtected(owner, declaring, receiver),
            _ => declaring.Assembly == assembly,
        };
    }

    /// <summary>
    /// Whether a derivation reaches the protected member but not through this receiver. A receiver of a
    /// shape no derivation can be read from is not refused here.
    /// </summary>
    public static bool ReceiverRefuses(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring, IMistType? receiver)
    {
        return accessibility == Accessibility.Protected
            && Nominal(receiver) is { } nominal
            && Admits(owner, assembly, accessibility, declaring)
            && !Admits(owner, assembly, accessibility, declaring, nominal);
    }

    public static bool CreationRefuses(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring)
    {
        return accessibility == Accessibility.Protected
            && Admits(owner, assembly, accessibility, declaring)
            && !Encloses(declaring, owner);
    }

    private static IMistType? Nominal(IMistType? receiver)
    {
        return receiver switch
        {
            TypeAlias { AliasedType: { } aliased } => Nominal(aliased),
            RefinedType refined => Nominal(refined.BaseType),
            IQualifiedType qualified => Nominal(qualified.ReferentType),
            ConcreteType or TypeParameter or ConstructedType { Definition: ConcreteType } => receiver,
            _ => null,
        };
    }

    private static bool Encloses(MistType declaring, MistType? owner)
    {
        for(var type = owner; type is not null; type = type.DeclaringType)
        {
            if(ReferenceEquals(type, declaring))
            {
                return true;
            }
        }

        return false;
    }

    private static bool AdmitsProtected(MistType? owner, MistType declaring, IMistType? receiver)
    {
        for(var type = owner; type is not null; type = type.DeclaringType)
        {
            if(ReferenceEquals(type, declaring)
                || (IsOrDerivesFrom(type, declaring) && (receiver is null || IsOrDerivesFrom(receiver, type))))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOrDerivesFrom(IMistType receiver, MistType ancestor)
    {
        if(receiver is TypeParameter parameter && ancestor is ClassType classType)
        {
            return Ancestry.PathTo(parameter, classType) is not null;
        }

        for(var current = receiver; current is not null;)
        {
            var definition = current is ConstructedType constructed ? constructed.Definition : current;
            if(ReferenceEquals(definition, ancestor))
            {
                return true;
            }

            current = (definition as ConcreteType)?.BaseType;
        }

        return false;
    }
}
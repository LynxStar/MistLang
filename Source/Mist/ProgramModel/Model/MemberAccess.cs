using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

internal static class MemberAccess
{
    public static bool Admits(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring)
    {
        return accessibility switch
        {
            Accessibility.Public => true,
            Accessibility.Private => Encloses(declaring, owner),
            Accessibility.Protected => DerivesFrom(owner, declaring),
            _ => declaring.Assembly == assembly,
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

    private static bool DerivesFrom(MistType? owner, MistType declaring)
    {
        for(var type = owner; type is not null; type = type.DeclaringType)
        {
            var current = type;
            while(current is not null)
            {
                if(ReferenceEquals(current, declaring))
                {
                    return true;
                }

                var baseType = (current as ConcreteType)?.BaseType;
                current = baseType is ConstructedType constructed ? constructed.Definition as MistType : baseType;
            }
        }

        return false;
    }
}
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private static bool NeedsSpecialization(UnionType union)
    {
        if(TypeParameterReach.Carried(union).Count == 0)
        {
            return false;
        }

        return OptionalUnion.InnerType(union) is not { } inner
            || (inner is TypeParameter parameter && !HasKindConstraint(parameter))
            ;
    }

    private static bool NeedsAssociatedStorageSpecialization(Method method)
    {
        return NeedsClosedAssociatedStorage(method.ReturnType, method.Modifiers.IsRef)
            || method.ParametersList.Exists(parameter => NeedsClosedAssociatedStorage(parameter.Type, parameter.Modifier.IsRef));
    }

    private static bool NeedsClosedAssociatedStorage(IMistType type, bool isRef)
    {
        if(!isRef && OptionalUnion.InnerType(type) is AssociatedType slot && SlotLift.Erased(slot) is not null)
        {
            return false;
        }

        return HasOpenSlotOptional(type);
    }

    private static bool HasOpenSlotOptional(IMistType type)
    {
        // An interface bound alone cannot distinguish nullable struct storage from a nullable reference.
        return type switch
        {
            UnionType union => (OptionalUnion.InnerType(union) is AssociatedType slot && !HasKindConstraint(slot))
                || union.Constituents.Any(HasOpenSlotOptional),
            ConstructedType constructed => constructed.TypeArguments.Any(HasOpenSlotOptional)
                || (constructed.Enclosing is { } enclosing && HasOpenSlotOptional(enclosing)),
            ITupleType tuple => tuple.ElementTypes.Any(HasOpenSlotOptional),
            FunctionType function => function.ParameterTypes.Any(HasOpenSlotOptional) || HasOpenSlotOptional(function.ReturnType),
            RefinedType refined => HasOpenSlotOptional(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => HasOpenSlotOptional(aliased),
            _ => false,
        };
    }

    private static bool HasKindConstraint(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Class or TypeParameterConstraintKind.Stampable,
        });
    }
}
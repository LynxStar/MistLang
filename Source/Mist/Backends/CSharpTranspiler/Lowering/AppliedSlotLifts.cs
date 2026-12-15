using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AppliedSlotLifts
{
    public static IReadOnlyList<AssociatedType> Through(TypeParameter receiver)
    {
        if(receiver.DeclaringMethod is not { } method)
        {
            return [];
        }

        var slots = new List<AssociatedType>();
        foreach(var type in method.ParametersList.Select(parameter => parameter.Type).Append(method.ReturnType))
        {
            // Erasing a slot inside a container changes the container's CLR type and can lose its storage identity.
            var shape = OptionalUnion.InnerType(type) ?? type;
            if(shape is TypeParameter)
            {
                continue;
            }

            foreach(var slot in TypeParameterReach.Collect(shape).OfType<AssociatedType>())
            {
                if(ReferenceEquals(slot.Receiver, receiver) && SlotLift.Erased(slot) is not null
                    && !slots.Exists(existing => ConversionRelation.IsIdentity(existing, slot)))
                {
                    slots.Add(slot);
                }
            }
        }

        return slots;
    }

    private static bool Lifts(AssociatedType type)
    {
        return type.Arguments.Count > 0 && Through(type.Receiver).Any(slot => ConversionRelation.IsIdentity(slot, type));
    }

    public static IMistType? Erased(IMistType type, bool optional = false)
    {
        if(type is AssociatedType applied && Lifts(applied) && (!optional || applied.ConstraintsList.Exists(
            constraint => constraint.Kind is TypeParameterConstraintKind.Class
                or TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable)))
        {
            return null;
        }

        return SlotLift.Erased(type);
    }
}
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Which fields are Owning_Slots (ownership-v3 Requirement 1.5, owned-fields Requirement 3): every instance field of
/// an Owned_Type, read off the declaration and its bases, and every element of an owned tuple, which needs the holder
/// because a tuple's element fields declare no type.
/// </summary>
internal static class OwnedSlots
{
    public static CloneDerivation Clones => FlowGraphs.Shared.Clones;

    public static bool IsOwned(Field field, IMistType? holder)
    {
        return IsOwned(field, holder, Clones);
    }

    public static bool IsOwned(Field field, IMistType? holder, CloneDerivation clones)
    {
        return !field.Modifiers.IsStatic
            && (OwnedDeclarations.IsOwned(field.DeclaringType) || ElementOf(field, holder, clones));
    }

    public static bool IsOwned(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } => IsOwned(field, field.DeclaringType),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } => IsOwned(field, receiver.Type),
            _ => false,
        };
    }

    public static bool IsOwnedValue(IMistType type)
    {
        return OwnedTypes.IsOwnedValue(type, Clones);
    }

    private static bool ElementOf(Field field, IMistType? holder, CloneDerivation clones)
    {
        if(holder is null || field.DeclaringType is not null)
        {
            return false;
        }

        var fields = OwnedTypes.Unwrapped(holder) switch
        {
            NamedTupleType named => named.Fields,
            TupleType tuple => tuple.PositionalFields,
            _ => [],
        };

        return fields.Contains(field) && OwnedTypes.IsOwnedType(holder, clones);
    }
}
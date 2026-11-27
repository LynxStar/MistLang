using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Which fields are Owning_Slots (ownership-v3 Requirement 1.5, owned-fields Requirement 3): every instance field of
/// an Owned_Type, read off the declaration and its bases, and every element of an owned tuple, which needs the holder
/// because a tuple's element fields declare no type. Ownership rules call <see cref="IsOwned(Field, IMistType?)"/>;
/// purity, readonly inference, lifetimes, clone derivation and emission keep <see cref="IsV2"/>, the field
/// modifiers ownership-v2 read, so widening the slots changes no rule outside ownership.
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
            && (IsV2(field) || OwnedDeclarations.IsOwned(field.DeclaringType) || ElementOf(field, holder, clones));
    }

    public static bool IsV2(Field field)
    {
        return OwnedProvenance.IsOwned(field);
    }

    public static IMistType? HolderOf(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } => field.DeclaringType,
            MemberAccessExpression { Receiver: var receiver } => receiver.Type,
            _ => null,
        };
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

    public static bool IsCopyable(IMistType type)
    {
        return OwnedTypes.IsCopyable(type, Clones);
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
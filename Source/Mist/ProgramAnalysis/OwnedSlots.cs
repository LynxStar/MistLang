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
/// because a tuple's element fields declare no type.
/// </summary>
internal static class OwnedSlots
{
    public static CloneDerivation Clones => FlowGraphs.Shared.Clones;

    public static string? OwnedSlot(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } when OwnedProvenance.IsOwned(field) => $"owned field '{field.Name}'",
            MemberAccessExpression { Member: FieldResult { Field: var field } } when OwnedProvenance.IsOwned(field) => $"owned field '{field.Name}'",
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers: { IsOwned: true, IsStatic: false } } property } } => $"owned property '{property.Name}'",
            PropertyReferenceExpression { Property: { Modifiers: { IsOwned: true, IsStatic: false } } property } => $"owned property '{property.Name}'",
            _ => null,
        };
    }

    public static bool IsOwned(Field field, IMistType? holder, CloneDerivation clones)
    {
        return !field.Modifiers.IsStatic
            && (OwnedDeclarations.IsOwned(field.DeclaringType) || ElementOf(field, holder, clones));
    }

    public static bool IsOwned(Expression target, CloneDerivation clones)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } => IsOwned(field, field.DeclaringType, clones),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } => IsOwned(field, receiver.Type, clones),
            _ => false,
        };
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
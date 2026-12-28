using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The fields that are Owning_Slots (ownership-v3 Requirement 1.5, owned-fields Requirement 3). An owned tuple's element
/// needs the holder to be told, because a tuple's element fields have no declaring type.
/// </summary>
internal static class OwnedSlots
{
    public static string? OwnedSlot(Expression target)
    {
        return SourcePlace.Of(target) switch
        {
            { Field: { } field } when OwnedProvenance.IsOwned(field) => $"owned field '{field.Name}'",
            { Property: { Modifiers: { IsOwned: true, IsStatic: false } } property } => $"owned property '{property.Name}'",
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
        var place = SourcePlace.Of(target);
        return place.Field is { } field && IsOwned(field, place.Receiver?.Type ?? field.DeclaringType, clones);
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
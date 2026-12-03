using System.Collections.Immutable;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

/// <summary>
/// A selection (switch, coalescing) forwards one of several values without owning any, so a reader looks through it to
/// the value each arm selects, as <see cref="Operands.Unwrapped"/> looks through a transparent conversion. A selection
/// whose arms all name one place IS that place; one whose arms disagree, or that selects a fresh value, has no single
/// place and stays as it is. A place is a local followed by the fields that hold an owned object or a resource.
/// </summary>
internal static class SelectedPlaces
{
    public static Expression Resolved(Expression expression)
    {
        var unwrapped = Operands.Unwrapped(expression);

        if(unwrapped is not (SwitchExpression or CoalesceExpression))
        {
            return unwrapped;
        }

        var leaves = Operands.Selected(unwrapped).ToList();
        var places = leaves.Select(PlaceOf).ToList();

        return places is [{ } first, ..] && places.All(place => place is { } named && Same(named, first)) ? leaves[0] : unwrapped;
    }

    private static (LocalVariable Root, ImmutableArray<Field> Path)? PlaceOf(Expression expression)
    {
        return Resolved(expression) switch
        {
            ResultIdentityExpression identity => PlaceOf(identity.Operand),
            LocalReferenceExpression { Local: var local } => (local, []),
            MemberAccessExpression { Receiver: var receiver, Member: FieldResult { Field: var field } }
                when Holds(field) && PlaceOf(receiver) is { } holder && (Tracked(holder.Root) || holder.Root.InfersOwnership) => (holder.Root, holder.Path.Add(field)),
            _ => null,
        };
    }

    private static bool Same((LocalVariable Root, ImmutableArray<Field> Path) left, (LocalVariable Root, ImmutableArray<Field> Path) right)
    {
        return ReferenceEquals(left.Root, right.Root) && left.Path.SequenceEqual(right.Path);
    }

    private static bool Holds(Field field)
    {
        return (OwnedProvenance.IsOwned(field) && !OwnedTypes.IsValue(field.Type) && !Origins.IsUnchangeable(field.Type))
            || OwnedStructCopies.HoldsOwnedObjects(field.Type);
    }

    private static bool Tracked(LocalVariable local)
    {
        var owned = local.Ownership == OwnershipKind.Owned
            && (!OwnedTypes.IsValue(local.Type) || ResultTransfers.Payloads(local.Type).Count > 0 || OwnedStructCopies.HoldsOwnedObjects(local.Type));

        return owned || OwnedTypes.Substructural(local.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }
}
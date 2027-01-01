using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// A selection (switch, coalescing) owns none of the values it forwards, so one whose arms all name one place IS that
/// place; one whose arms disagree, or that selects a fresh value, has no single place and stays as it is. A place is a
/// local followed by the fields that hold an owned object or a resource.
/// </summary>
internal static class SelectedPlaces
{
    public static Expression Resolved(Expression expression)
    {
        return PlacePaths.Selection(expression, Holds, Tracked);
    }

    private static bool Holds(Field field)
    {
        return (OwnedProvenance.IsOwned(field) && !OwnedTypes.IsValue(field.Type) && !Origins.IsUnchangeable(field.Type))
            || OwnedStructCopies.HoldsOwnedObjects(field.Type);
    }

    internal static bool Tracked(LocalVariable local)
    {
        return (local.Ownership == OwnershipKind.Owned && (!OwnedTypes.IsValue(local.Type) || ResultTransfers.Payloads(local.Type).Count > 0 || OwnedStructCopies.HoldsOwnedObjects(local.Type)))
            || OwnedTypes.Substructural(local.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }
}
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The decisions of ownership-v3 Requirement 11 that read types and declarations only. Mist proves nothing about .NET
/// code, so: a linear or relevant value is never moved there, since .NET would never drop it; a .NET result of an
/// owned value type is unproven unless it is a task .NET creates per call; and a Mist member .NET calls back may not
/// take a tier .NET cannot give. The level a filler needs of <c>this</c> is the caller's to supply, from the filler's
/// signature.
/// </summary>
internal static class ClrBoundary
{
    public static bool Obligation(IMistType argument)
    {
        return OwnedTypes.DisciplineOf(argument) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    public static bool OwnsResult(object? member, IMistType result, CloneDerivation clones)
    {
        return ForeignMembers.Is(member) && OwnedTypes.IsOwnedValue(result, clones)
            && ((member is Constructor { DeclaringType: { } owner } && owner.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName)
                || ForeignMembers.ReturnsFreshTask(member, result, clones));
    }

    public static string? CallbackFault(Method filler, IMistType? owner, ThisTier level, CloneDerivation clones)
    {
        var receiver = owner is not null && !filler.Modifiers.IsStatic && OwnedTypes.IsOwnedValue(owner, clones);

        if(receiver && level == ThisTier.Owned)
        {
            return "it takes 'this' owned, and .NET keeps the object it calls it on";
        }

        var owned = filler.ParametersList.Where(parameter => OwnedTypes.IsOwnedValue(parameter.Type, clones)).ToList();

        if(owned.Find(parameter => parameter.Modifier is { Ownership: OwnershipKind.Owned } or { IsRef: true, Ownership: OwnershipKind.Borrowed }) is { } taken)
        {
            return $"parameter '{taken.Name}' takes an owned value {(taken.Modifier.IsRef ? "'borrowed ref'" : "'owned'")}, and .NET passes only values it keeps";
        }

        var positions = owned.Count + (receiver ? 1 : 0);
        var borrowed = owned.Find(parameter => parameter.Modifier.Ownership == OwnershipKind.Borrowed);
        var borrowedThis = receiver && level == ThisTier.Borrowed;

        if(positions > 1 && (borrowed is not null || borrowedThis))
        {
            var lent = borrowed is not null ? $"parameter '{borrowed.Name}'" : "'this'";
            return $"{lent} is borrowed beside another owned value, and .NET may pass one object in both places";
        }

        return null;
    }
}
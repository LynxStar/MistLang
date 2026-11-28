using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    /// <summary>
    /// A field lease (ownership-v3 Requirement 10.1's rule for a field): an owned field reached through <c>this</c>, the
    /// extension receiver or a declared lease, whose state the flow holds, is granted at the tier it is reached through,
    /// capped at borrowed, and the holder keeps it. A field of a candidate is still anchored through <see cref="Anchored"/>,
    /// since the flow does not connect a loan of an alias's field to the place the alias names.
    /// </summary>
    private bool Leased(Expression leaf)
    {
        var read = OwnershipAnalyzer.Unwrapped(leaf);
        return read is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } && OwnedSlots.IsOwnedValue(read.Type) && OwnedSlots.IsOwned(read)
            && Place.Of(read, selfRoot) is { IsRoot: false } place && LeaseRoot(place.Root);
    }

    private bool LeasesField(LocalVariable binding)
    {
        return bindings.TryGetValue(binding, out var installed) && OwnershipAnalyzer.Selected(installed).Any(Leased);
    }

    private bool LeaseRoot(LocalVariable root)
    {
        return ReferenceEquals(root, selfRoot) || IsReceiver(root)
            || (!IsCandidate(root) && !OwnershipAnalyzer.Tracked(root) && ThisTiers.Declared(root) is > ThisTier.None and < ThisTier.Owned);
    }

    private static ThisTier Capped(ThisTier tier)
    {
        return tier < ThisTier.Borrowed ? tier : ThisTier.Borrowed;
    }
}
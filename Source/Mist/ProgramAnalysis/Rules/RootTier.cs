using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis.Rules;

internal enum RootTier
{
    Owned,
    SlotLease,
    Borrowed,
    Frozen,
    ReadonlyRef,
    Copied,
}

/// <summary>
/// The tier a root of flow state is held at (ownership-v3 Requirement 7): the one answer the flow's leases, holds and pins
/// read. A <c>borrowed ref</c> parameter is a lease of a slot; an inferred local is the tier inference chose, a copied loan
/// below frozen included; a declared lease its keyword; <c>this</c> the member's own tier; an owned binding, candidate or
/// single-holder local owned; a context clause binding of an owned value borrowed, the lease its caller's installation lends. A candidate inference failed holds nothing, and a root with none of these is no root.
/// </summary>
internal static class RootTiers
{
    public static RootTier? Of(LocalVariable local, LocalOwnership locals, ThisTiers tiers)
    {
        if(local.Parameter is { Modifier: { IsRef: true, Ownership: OwnershipKind.Borrowed } })
        {
            return RootTier.SlotLease;
        }

        if(locals.Failed(local))
        {
            return null;
        }

        if(ThisPlaces.OriginOf(local) is var (member, body))
        {
            return From(ThisTiers.Source(member, body, tiers));
        }

        if(locals.IsReceiver(local))
        {
            return From(locals.Of(local));
        }

        if(LocalOwnership.IsClauseLease(local))
        {
            return RootTier.Borrowed;
        }

        if(locals.IsLoan(local))
        {
            return locals.Of(local) switch
            {
                ThisTier.Borrowed => RootTier.Borrowed,
                ThisTier.Frozen => RootTier.Frozen,
                _ when OwnedSlots.IsOwnedValue(local.Type) => RootTier.Copied,
                _ => RootTier.ReadonlyRef,
            };
        }

        switch(DeclarationTiers.Honoured(local, OwnedSlots.Clones))
        {
            case OwnershipKind.Frozen:
                return RootTier.Frozen;
            case OwnershipKind.Borrowed:
                return RootTier.Borrowed;
        }

        if(local is { IsRef: true, IsReadonly: true } or { Parameter.Modifier: { IsRef: true, IsReadonly: true } })
        {
            return RootTier.ReadonlyRef;
        }

        return !local.IsRef && (OwnershipAnalyzer.Tracked(local) || (LocalOwnership.IsCandidate(local) && locals.Of(local) == ThisTier.Owned) || locals.OwnsBinding(local))
            ? RootTier.Owned
            : local is { IsContextBound: true, IsRef: false } && OwnedSlots.IsOwnedValue(local.Type) ? RootTier.Borrowed : null;
    }

    private static RootTier? From(ThisTier tier)
    {
        return tier switch
        {
            ThisTier.Owned => RootTier.Owned,
            ThisTier.Borrowed => RootTier.Borrowed,
            ThisTier.Frozen => RootTier.Frozen,
            ThisTier.ReadonlyRef => RootTier.ReadonlyRef,
            _ => null,
        };
    }
}
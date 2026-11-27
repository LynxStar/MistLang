using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A <c>borrowed ref</c> parameter (ownership-v3 Requirement 7.5) is a root of flow state the flow judges, pins and holds,
/// it grants borrowed access to what it is passed on to, and it never owns its value: the caller's location does, so it is
/// never homed, dropped or moved into an owned destination.
/// </summary>
[Trait("Tier", "1")]
public sealed class SlotLeaseRootTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void ABorrowedRefParameterIsASlotLeaseRoot()
    {
        var s = Bound(Parameter("s", f.Ticket, OwnershipKind.Borrowed, isRef: true));

        Assert.Equal(RootTier.SlotLease, RootTiers.Of(s, LocalOwnership.Empty, new ThisTiers()));
    }

    [Fact]
    public void ABorrowedRefParameterGrantsBorrowedAccess()
    {
        Assert.Equal(ThisTier.Borrowed, ThisTiers.Declared(Bound(Parameter("s", f.Engine, OwnershipKind.Borrowed, isRef: true))));
    }

    [Fact]
    public void ABorrowedRefParameterIsNeverHomed()
    {
        Assert.False(LifetimeOwners.Owns(f.Ticket, isRef: true, OwnershipKind.Borrowed));
        Assert.False(LifetimeOwners.Owns(f.Ticket, isRef: true, OwnershipKind.Owned));
    }
}
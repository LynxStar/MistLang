using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LocalOwnershipDecisionTests
{
    [Theory]
    [InlineData(ThisTier.None, true, false, false, false, false, ThisTier.None)]
    [InlineData(ThisTier.Frozen, true, false, false, false, false, ThisTier.Frozen)]
    [InlineData(ThisTier.ReadonlyRef, true, true, false, false, false, ThisTier.ReadonlyRef)]
    [InlineData(ThisTier.Owned, false, true, false, false, false, ThisTier.Owned)]
    [InlineData(ThisTier.Owned, true, false, false, false, false, ThisTier.Owned)]
    [InlineData(ThisTier.Owned, true, true, false, false, false, ThisTier.Borrowed)]
    [InlineData(ThisTier.Owned, true, true, true, false, false, ThisTier.Frozen)]
    [InlineData(ThisTier.Owned, true, true, true, true, false, ThisTier.ReadonlyRef)]
    [InlineData(ThisTier.Borrowed, true, true, true, false, false, ThisTier.Frozen)]
    public void ACandidateTakesTheMostItsSourceGrantsUnderItsLaterUses(ThisTier source, bool forwards, bool later, bool overlapping, bool mutating, bool copied, ThisTier expected)
    {
        Assert.Equal(expected, LocalOwnership.Choose(source, forwards, later, overlapping, mutating, copied));
    }

    [Theory]
    [InlineData(ThisTier.Owned, true, ThisTier.Frozen)]
    [InlineData(ThisTier.Borrowed, false, ThisTier.Frozen)]
    [InlineData(ThisTier.ReadonlyRef, false, ThisTier.ReadonlyRef)]
    [InlineData(ThisTier.Owned, false, ThisTier.Owned)]
    public void ANonCopyableOwnedStructIsNeverAnInferredBorrow(ThisTier source, bool later, ThisTier expected)
    {
        Assert.Equal(expected, LocalOwnership.Choose(source, forwards: true, later, overlapping: false, mutatingOverlap: false, copied: true));
    }
}
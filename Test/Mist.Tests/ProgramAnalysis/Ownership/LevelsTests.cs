using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class LevelsTests
{
    [Theory]
    [InlineData(ThisTier.Frozen, ThisTier.Borrowed, ThisTier.Frozen)]
    [InlineData(ThisTier.Owned, ThisTier.ReadonlyRef, ThisTier.Owned)]
    [InlineData(null, ThisTier.Borrowed, ThisTier.Borrowed)]
    [InlineData(null, ThisTier.Frozen, ThisTier.Frozen)]
    [InlineData(null, ThisTier.Owned, ThisTier.Owned)]
    public void AMethodNeedsTheLevelItWritesAndOtherwiseTheOneItsBodyProves(ThisTier? written, ThisTier inferred, ThisTier expected)
    {
        Assert.Equal(expected, Levels.OfMethod(written, inferred));
    }

    [Theory]
    [InlineData(null, ThisTier.None, ThisTier.Borrowed)]
    [InlineData(null, ThisTier.Owned, ThisTier.Owned)]
    [InlineData(ThisTier.Frozen, ThisTier.Borrowed, ThisTier.Frozen)]
    public void ADeclaredDropNeedsAtLeastBorrowedAndOtherwiseWhatAMethodNeeds(ThisTier? written, ThisTier inferred, ThisTier expected)
    {
        Assert.Equal(expected, Levels.OfDrop(written, inferred));
    }

    [Fact]
    public void AMethodThatUsesNothingOfThisStillNeedsReadonlyRef()
    {
        Assert.Equal(ThisTier.ReadonlyRef, Levels.OfMethod(written: null, inferred: ThisTier.None));
    }

    [Theory]
    [InlineData(ThisTier.Frozen, false, false, false, ThisTier.Frozen)]
    [InlineData(ThisTier.Owned, true, false, false, ThisTier.Owned)]
    [InlineData(null, true, false, false, ThisTier.ReadonlyRef)]
    [InlineData(null, true, true, false, ThisTier.ReadonlyRef)]
    [InlineData(null, false, false, true, ThisTier.ReadonlyRef)]
    [InlineData(null, false, true, false, ThisTier.Borrowed)]
    [InlineData(null, false, false, false, ThisTier.Borrowed)]
    public void AnAbstractMemberNeedsWhatItWritesAndBorrowedWhenItWritesNothing(
        ThisTier? written, bool isReadonly, bool isLocal, bool isPure, ThisTier expected)
    {
        Assert.Equal(expected, Levels.OfAbstractMember(written, new Promise(isReadonly, isLocal, isPure)));
    }

    [Theory]
    [InlineData(true, false, false, ThisTier.Borrowed, ThisTier.ReadonlyRef)]
    [InlineData(false, true, false, ThisTier.Frozen, ThisTier.ReadonlyRef)]
    [InlineData(false, false, true, ThisTier.None, ThisTier.ReadonlyRef)]
    [InlineData(false, false, true, ThisTier.ReadonlyRef, ThisTier.ReadonlyRef)]
    [InlineData(false, false, true, ThisTier.Frozen, ThisTier.Borrowed)]
    [InlineData(false, false, true, ThisTier.Borrowed, ThisTier.Borrowed)]
    [InlineData(false, false, false, ThisTier.None, ThisTier.Borrowed)]
    [InlineData(false, false, false, ThisTier.Borrowed, ThisTier.Borrowed)]
    public void AGetterNeedsReadonlyRefOnlyWhenAutoOrProvenReadonly(
        bool auto, bool writtenReadonly, bool inferredReadonly, ThisTier bodyNeeds, ThisTier expected)
    {
        var written = new Promise(writtenReadonly, Local: false, Pure: false);
        var inferred = new Promise(inferredReadonly, Local: false, Pure: false);

        Assert.Equal(expected, Levels.OfGetter(auto, written, inferred, bodyNeeds));
    }

    [Fact]
    public void ASetterNeedsBorrowed()
    {
        Assert.Equal(ThisTier.Borrowed, Levels.OfSetter());
    }

    [Theory]
    [InlineData(false, false, OwnershipKind.Owned, "Move")]
    [InlineData(false, false, OwnershipKind.Borrowed, "Borrow")]
    [InlineData(false, true, OwnershipKind.Borrowed, "SlotBorrow")]
    [InlineData(false, false, OwnershipKind.Frozen, "Freeze")]
    [InlineData(true, true, OwnershipKind.Unrestricted, "LiveView")]
    [InlineData(false, false, OwnershipKind.Unrestricted, "")]
    [InlineData(false, true, OwnershipKind.Unrestricted, "")]
    [InlineData(true, false, OwnershipKind.Unrestricted, "")]
    [InlineData(false, true, OwnershipKind.Owned, "")]
    [InlineData(false, true, OwnershipKind.Frozen, "")]
    public void AParametersTierDecidesTheAction(bool isReadonly, bool isRef, OwnershipKind ownership, string action)
    {
        var expected = action.Length == 0 ? (UseAction?)null : Enum.Parse<UseAction>(action);

        Assert.Equal(expected, Levels.OfArgument(new ParameterModifier(isReadonly, isRef, ownership)));
    }
}
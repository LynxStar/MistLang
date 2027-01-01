using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReturnedAliasOwnershipTests
{
    private const string LentReferenceEscapes = "MIST0508";
    private const string Writes = "MIST0137";
    private const string CallsImpure = "MIST0139";

    private readonly PurityFragments fragments = new();
    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void CloneReturningThisIntoAnOwnedBinding()
    {
        Refused(fragments.InsertedClone(PurityFragments.CloneShape.ReturnsThis, PurityFragments.CloneDestination.Binding), LentReferenceEscapes, "return readonly ref 'this'");
    }

    [Fact]
    public void CloneReturningThisIntoAnOwnedParameter()
    {
        Refused(fragments.InsertedClone(PurityFragments.CloneShape.ReturnsThis, PurityFragments.CloneDestination.Parameter), LentReferenceEscapes, "return readonly ref 'this'");
    }

    [Fact]
    public void CloneReturningThisInsideAReadonlyMember()
    {
        Refused(fragments.InsertedClone(PurityFragments.CloneShape.ReturnsThis, PurityFragments.CloneDestination.Receiver), LentReferenceEscapes, "return readonly ref 'this'");
    }

    [Fact]
    public void InsertedCloneCannotConsumeAFrozenSource()
    {
        Refused(fragments.InsertedClone(PurityFragments.CloneShape.TakesThisOwned, PurityFragments.CloneDestination.Binding), "MIST0231", "Clone");
    }

    [Fact]
    public void InsertedCloneOfAnOwnedReturningClone_IsFresh()
    {
        Assert.Empty(fragments.InsertedClone(PurityFragments.CloneShape.ReturnsFreshOwned, PurityFragments.CloneDestination.Binding));
    }

    [Fact]
    public void WithOwnedMethodReturningThisOnAnUnrestrictedAliasGivesAnExternalObjectAsOwn()
    {
        Refused(fragments.WithOwnedReturnOfThisThroughAnAlias(), Writes, "field 'N'");
    }

    [Fact]
    public void AnOwnedReturnCannotReuseAValueMovedIntoAField()
    {
        Refused(fragments.OwnedReturnOfAFreshLocalKeptByAField(), "MIST0227", "'b'");
    }

    [Fact]
    public void EnumVariantAnsweredOwnAlthoughASharedStaticInstance()
    {
        Refused(fragments.EnumVariantOfAClassHoldingMutableState(), CallsImpure, "'Add'");
    }

    [Fact]
    public void OwnedSlotAnsweredByAnOwnedReturn()
    {
        Assert.Empty(soundness.OwnedSlotAnsweredByAnOwnedReturn());
    }

    [Fact]
    public void PureMethodWritesTheOwnedResultOfAnOwnedSlot()
    {
        Assert.Empty(soundness.PureMethodWritesTheOwnedResultOfAnOwnedSlot());
    }
}
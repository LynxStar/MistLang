using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnedDestinationTests
{
    private const string LentReferenceEscapes = "MIST0508";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void OwnedBindingInitializedFromABorrowedReference()
    {
        Refused(fragments.OwnedBindingInitializedFrom(OwnershipKind.Borrowed), LentReferenceEscapes, "in 'b'");
    }

    [Fact]
    public void OwnedBindingInitializedFromAFrozenReference()
    {
        Refused(fragments.OwnedBindingInitializedFrom(OwnershipKind.Frozen), LentReferenceEscapes, "in 'b'");
    }

    [Fact]
    public void OwnedBindingReassignedFromAnExternal()
    {
        Refused(fragments.OwnedBindingReassignedFromAnExternal(), LentReferenceEscapes, "in 'b'");
    }

    [Fact]
    public void AnOwnedMethodParameterRefusesABorrowedArgument()
    {
        Refused(fragments.OwnedMethodParameterFedABorrowedReference(), LentReferenceEscapes, "to parameter 'b'");
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void AnOwnedConstructorParameterRefusesALease(OwnershipKind ownership)
    {
        Refused(fragments.OwnedConstructorParameterFed(ownership), LentReferenceEscapes, "to parameter 'inner'");
    }

    [Fact]
    public void OwnedSlotProvenanceIsEnforcedOutsidePureScopes()
    {
        Refused(fragments.UnmarkedMethodStoresABorrowedParameterInAnOwnedField(), LentReferenceEscapes, "in 'B'");
    }

    [Fact]
    public void OwnedBindingMovedFromAnOwnedBinding()
    {
        Assert.Empty(fragments.OwnedBindingMovedFromAnOwnedBinding());
    }

    [Fact]
    public void OwnedConstructorParameterFedAnOwnedLocal()
    {
        Assert.Empty(fragments.OwnedConstructorParameterFedALocal(OwnershipKind.Owned));
    }

    [Fact]
    public void OwnedConstructorParameterFedAnInferredOwner()
    {
        Assert.Empty(fragments.OwnedConstructorParameterFedALocal(OwnershipKind.Unrestricted));
    }
}
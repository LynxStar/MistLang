using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class StoredAliasOwnershipTests
{
    private const string StoresUnowned = "MIST0141";
    private const string Writes = "MIST0137";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void LocalReadonlyObjectInitializerStoresUnownedIntoOwnedField()
    {
        Refused(fragments.LocalReadonlyObjectInitializer(fromThis: false), StoresUnowned, "'ext'");
    }

    [Fact]
    public void PurityAdmitsAnInitializerStoreOfAValueTheScopeOwns()
    {
        Assert.Empty(fragments.LocalReadonlyObjectInitializer(fromThis: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteThroughARefLocalOrARefReturnIntoAnOwnedSlotSkipsTheStoreRule(bool throughCall)
    {
        Refused(fragments.WriteThroughARefIntoAnOwnedSlot(throughCall), StoresUnowned, "'ext'");
    }

    [Fact]
    public void ARefLocalCannotAliasAnOwnedFieldInAnUnmarkedScope()
    {
        Refused(fragments.RefLocalAliasingAnOwnedField(), "MIST0614", "Held");
    }

    [Fact]
    public void OwnedBindingStoredIntoANonOwningFieldIsRefusedAtTheStore()
    {
        Refused(fragments.OwnedBindingStoredThenMoved(intoTuple: false), "MIST0486", "non-owning field 'Plain'");
    }

    [Fact]
    public void OwnedBindingStoredIntoATupleIsMoved()
    {
        Refused(fragments.OwnedBindingStoredThenMoved(intoTuple: true), "MIST0227", "'o'");
    }

    [Fact]
    public void DeconstructionIntoAFreshLocalAliasesAnExternalArgument()
    {
        Refused(fragments.Deconstruction(PurityFragments.DeconstructionSite.FreshLocal), Writes, "field 'N'");
    }

    [Fact]
    public void PureMethodWritesAFrozenInputThroughADeconstructionTarget()
    {
        Refused(fragments.Deconstruction(PurityFragments.DeconstructionSite.FrozenField), Writes, "field 'N'");
    }
}
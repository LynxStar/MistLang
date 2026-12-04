using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StructLeaseDecisionTests
{
    [Theory]
    [InlineData("owned struct", "Borrowed", true, false, "Clone")]
    [InlineData("owned struct", "Borrowed", false, true, "Clone")]
    [InlineData("linear struct", "Borrowed", true, false, "Location")]
    [InlineData("affine struct", "Borrowed", true, false, "Location")]
    [InlineData("refined linear struct", "Borrowed", true, false, "Location")]
    [InlineData("owned struct", "ReadonlyRef", true, false, "ReadonlyLocation")]
    [InlineData("affine struct", "ReadonlyRef", true, false, "ReadonlyLocation")]
    [InlineData("owned struct", "Frozen", true, false, "FrozenCopy")]
    [InlineData("affine struct", "Frozen", false, true, "FrozenCopy")]
    [InlineData("owned struct", "Owner", true, false, "AsDeclared")]
    [InlineData("owned struct", null, true, false, "AsDeclared")]
    [InlineData("owned class", "Borrowed", true, false, "AsDeclared")]
    [InlineData("linear struct", "Borrowed", false, false, "NonAddressable")]
    [InlineData("linear struct", "Borrowed", false, true, "NonAddressable")]
    [InlineData("owned struct", "ReadonlyRef", false, false, "NonAddressable")]
    [InlineData("affine struct", "Borrowed", true, true, "AsyncLocation")]
    [InlineData("affine struct", "ReadonlyRef", true, true, "AsyncLocation")]
    public void CheckedTierAndTypeChooseTheLeaseForm(string type, string? inferred, bool addressable, bool asynchronous, string expected)
    {
        var (shape, clones) = type == "owned struct" ? OwnedStruct() : (LendingConventionTests.Type(type), null);
        var local = new LocalVariable("lease", shape) { InfersOwnership = true };
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) && inferred is not null ? Enum.Parse<Holder>(inferred) : null, _ => null, clones);

        Assert.Equal(Enum.Parse<StructLease>(expected), StructLeases.Of(local, tiers, addressable, asynchronous));
    }

    [Theory]
    [InlineData(false, "AsDeclared")]
    [InlineData(true, "ReadonlyLocation")]
    public void WrittenReadonlyRefUsesTheDeclarationForAnOrdinaryStruct(bool owned, string expected)
    {
        var (type, clones) = owned ? OwnedStruct() : (HandBuiltModel.Struct("Counter"), null);
        var local = new LocalVariable("lease", type) { IsRef = true, IsReadonly = true };
        var tiers = new LocalTiers(_ => Holder.Borrowed, _ => null, clones);

        Assert.Equal(Enum.Parse<StructLease>(expected), StructLeases.Of(local, tiers, addressable: true, asynchronous: false));
    }

    [Fact]
    public void AWrittenAffineBorrowUsesTheLendersLocation()
    {
        var local = new LocalVariable("lease", LendingConventionTests.Type("affine struct")) { Ownership = OwnershipKind.Borrowed };
        var tiers = new LocalTiers(_ => Holder.Frozen, _ => null);

        Assert.Equal(StructLease.Location, StructLeases.Of(local, tiers, addressable: true, asynchronous: false));
    }

    private static (IMistType Type, CloneDerivation Clones) OwnedStruct()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var structure = (StructType)type;
        structure.Modifiers = structure.Modifiers with { IsOwned = true };
        return (structure, clones);
    }
}
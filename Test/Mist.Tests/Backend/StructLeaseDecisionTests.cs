using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StructLeaseDecisionTests
{
    [Theory]
    [InlineData("owned struct", "Borrowed", true, false, "Location")]
    [InlineData("owned struct", "Borrowed", true, true, "AsyncLocation")]
    [InlineData("readonly owned struct", "Borrowed", true, false, "Clone")]
    [InlineData("owned struct", "Borrowed", false, true, "NonAddressable")]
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
        var (shape, clones) = type switch
        {
            "owned struct" => OwnedStruct(),
            "readonly owned struct" => OwnedStruct(readonlyStruct: true),
            _ => (LendingConventionTests.Type(type), null),
        };
        var local = new LocalVariable("lease", shape) { InfersOwnership = true };
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, local) && inferred is not null ? Enum.Parse<Holder>(inferred) : null, _ => null, clones);

        Assert.Equal(Enum.Parse<StructLease>(expected), StructLeases.Of(local, tiers, addressable, asynchronous));
    }

    [Theory]
    [InlineData("linear struct", "Borrowed", false, true)]
    [InlineData("linear type parameter", "Borrowed", false, true)]
    [InlineData("linear class", "Borrowed", false, false)]
    [InlineData("affine struct", "Owner", true, true)]
    [InlineData("linear struct", "Owner", false, false)]
    [InlineData("linear struct", "Frozen", true, false)]
    [InlineData("affine struct", "ReadonlyRef", false, false)]
    [InlineData("owned struct", "Borrowed", false, true)]
    public void OnlyAMutableLocationLeaseUsesThePatternSource(string shape, string tier, bool held, bool located)
    {
        var binding = new LocalVariable("e", LendingConventionTests.Type(shape));
        var tiers = new LocalTiers(_ => Enum.Parse<Holder>(tier), _ => null);

        Assert.Equal(located, StructLeases.PatternUsesLocation(binding, tiers, held));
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

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, false, false, "AsDeclared")]
    [InlineData(OwnershipKind.Unrestricted, false, true, "Location")]
    [InlineData(OwnershipKind.Borrowed, false, false, "Location")]
    [InlineData(OwnershipKind.Unrestricted, true, false, "AsDeclared")]
    public void ATupleLeaseUsesTheLendersLocationOnlyWhereItWritesBorrowedOrIsBoundFromALease(OwnershipKind written, bool isReadonlyRef, bool bound, string expected)
    {
        var local = new LocalVariable("lease", LendingConventionTests.Type("tuple owned struct")) { Ownership = written, IsRef = isReadonlyRef, IsReadonly = isReadonlyRef };
        var tiers = new LocalTiers(_ => Holder.Borrowed, _ => null, bound: bound ? _ => true : null);

        Assert.Equal(Enum.Parse<StructLease>(expected), StructLeases.Of(local, tiers, addressable: true, asynchronous: false));
        Assert.Equal(expected == "Location", StructLeases.PatternUsesLocation(local, tiers, switchHoldsValue: false));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Borrowed, true)]
    public void ATupleLeaseResumesByCopyOnlyWhereItWritesBorrowed(OwnershipKind written, bool resumes)
    {
        var type = LendingConventionTests.Type("tuple owned struct");
        var declaration = new LocalDeclarationStatement(new LocalVariable("lease", type) { Ownership = written }, LifetimeFragments.Ref(new LocalVariable("lender", type)));
        var tiers = new LocalTiers(_ => Holder.Borrowed, _ => null);

        Assert.Equal(resumes, BodyEmitter.ResumesByCopy(declaration, tiers, null));
    }

    [Fact]
    public void AWrittenAffineBorrowUsesTheLendersLocation()
    {
        var local = new LocalVariable("lease", LendingConventionTests.Type("affine struct")) { Ownership = OwnershipKind.Borrowed };
        var tiers = new LocalTiers(_ => Holder.Frozen, _ => null);

        Assert.Equal(StructLease.Location, StructLeases.Of(local, tiers, addressable: true, asynchronous: false));
    }

    [Theory]
    [InlineData("owner", true)]
    [InlineData("unrestricted", true)]
    [InlineData("borrowed", false)]
    [InlineData("readonly", false)]
    [InlineData("ref", false)]
    [InlineData("stack-only", false)]
    [InlineData("receiver", false)]
    [InlineData("context", false)]
    [InlineData("parameter", false)]
    [InlineData("narrowed", false)]
    [InlineData("computed", false)]
    public void OnlyAnIndependentValueLocalCanBeReusedAcrossAnAwait(string kind, bool reusable)
    {
        var structure = (StructType)LendingConventionTests.Type("affine struct");
        structure.Modifiers = structure.Modifiers with { IsRef = kind == "stack-only" };
        var lender = new LocalVariable("lender", structure)
        {
            IsRef = kind == "ref",
            IsReceiver = kind == "receiver",
            IsContextBound = kind == "context",
            Parameter = kind == "parameter" ? new Parameter("lender", structure) : null,
            InfersOwnership = true,
        };
        var tiers = new LocalTiers(_ => kind switch
        {
            "owner" => Holder.Owner,
            "borrowed" => Holder.Borrowed,
            "readonly" => Holder.ReadonlyRef,
            _ => null,
        }, _ => null);
        Expression source = kind == "computed"
            ? new DefaultExpression(HandBuiltModel.Node(), structure)
            : new LocalReferenceExpression(HandBuiltModel.Node(), lender, kind == "narrowed" ? HandBuiltModel.Struct("Narrowed") : null);

        Assert.Same(reusable ? lender : null, StructLeases.ResumableLender(source, tiers));
    }

    private static (IMistType Type, CloneDerivation Clones) OwnedStruct(bool readonlyStruct = false)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var structure = (StructType)type;
        structure.Modifiers = structure.Modifiers with { IsOwned = true, IsReadonly = readonlyStruct };
        return (structure, clones);
    }
}
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Waits;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "2")]
public sealed class PackedLayoutTests
{
    [Fact]
    public void OnlyWholeRegionsFixSizeAndAlignmentAndSupplyEquality()
    {
        var packet = Layout(true);
        var group = Layout(false);

        var packed = Assert.IsType<PackedValueLayout>(packet.Packed);
        Assert.Equal(3, packed.Size);
        Assert.Equal(1, packed.Pack);
        Assert.Equal(packed.Contract, Assert.Single(packet.Contracts));
        Assert.Equal(new CsNamed("System", "IEquatable"), packed.Contract.Definition);
        Assert.Equal(Assert.Single(packed.Contract.Arguments), Assert.Single(packed.Typed!.Parameters));
        _ = Assert.IsType<CsNullable>(Assert.Single(packed.ObjectEquality!.Parameters));
        Assert.NotNull(packed.Hash);
        Assert.Null(group.Packed);
        Assert.Empty(group.Contracts);
    }

    [Fact]
    public void AnOverloadRequiresAnExplicitSlotAndAnExistingConformanceKeepsItsOwnSlot()
    {
        var owner = new CsNamed("Probe", "Packet");
        var overload = new CsSignature(owner, "Equals", new CsNamed("System", "Boolean"), false, [owner]);
        var automatic = PackedValueLayout.Choose(1, owner, [], [overload]);
        var written = PackedValueLayout.Choose(1, owner, [new CsConstructed(new CsNamed("System", "IEquatable"), [owner])], [overload]);

        Assert.True(automatic.Explicit);
        Assert.NotNull(automatic.Typed);
        Assert.Null(written.Typed);
        Assert.NotNull(written.ObjectEquality);
    }

    [Fact]
    public void OnlyAnInstanceObjectSignatureOccupiesTheGeneratedOverride()
    {
        var packet = HandBuiltModel.Struct("Packet");
        packet.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, 1, null));
        var key = MethodKey.Plain(new Method("Equals", new HandBuiltModel().Type("Boolean"),
            [new Parameter("other", UnknownType.Instance)], default)
        { DeclaringType = packet });
        var owner = new CsNamed("Probe", "Packet");
        var method = new CsSignature(owner, "Equals", new CsNamed("System", "Boolean"), false, [new CsNamed("System", "Object")])
        {
            Access = Accessibility.Public,
        };

        var answer = PackedValueLayout.ReserveOverrides(key, method, name => name + "_1");
        var collision = PackedValueLayout.ReserveOverrides(key, method with { Static = true }, name => name + "_1");

        Assert.True(answer.ObjectOverride);
        Assert.Null(PackedValueLayout.Choose(1, owner, [], [answer]).ObjectEquality);
        Assert.Equal("Equals_1", collision.Name);
        Assert.NotNull(PackedValueLayout.Choose(1, owner, [], [collision]).ObjectEquality);
    }

    private static TypeLayout Layout(bool whole)
    {
        var type = HandBuiltModel.Struct("Packet");
        type.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), whole, 3, null));
        var table = new MemberTable(type, null, [], [], [], []);
        var program = new ClosedProgram(null, [new ClosedType(type, type, table, [], [])], [type], []);
        return Representation.Choose(new AnalyzedProgram(program, [], [])).Layouts[type];
    }
}
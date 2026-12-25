using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedRepresentationTests
{
    [Fact]
    public void NestedPackedStorageRequiresItsGenericEnclosingDeclarations()
    {
        var outer = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        var inner = new StructType("Inner", "Probe", outer.Scope, outer, null);
        inner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));

        Assert.Equal(new MemberType[] { inner, outer }, UnionSpecialization.PackedDeclarations([outer, inner]));
    }

    [Fact]
    public void GeneratedPathsStayInternalAndDoNotNamePrivateNestedTypes()
    {
        var owner = HandBuiltModel.Struct("Packet");
        var inner = HandBuiltModel.Struct("Part");
        var hidden = new StructType("Hidden", "Probe", inner.Scope, inner, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        var byteType = new StructType("Byte", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        inner.FieldsList.Add(new Field("Secret", hidden, default, default) { DeclarationNode = HandBuiltModel.Node() });
        inner.FieldsList.Add(new Field("Visible", byteType, default, default) { DeclarationNode = HandBuiltModel.Node() });
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Part", inner, default, default), 0, HandBuiltModel.Node()));
        using var packing = PackedEmitter.Enter(owner, null);
        var writer = new CSharpWriter();

        PackedEmitter.EmitStorage("Packet", writer);

        var text = writer.ToString();
        Assert.Contains("internal byte ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("public byte \u01c0Packed_", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden \u01c0Packed_", text, StringComparison.Ordinal);
        Assert.DoesNotContain("InlineArray", text, StringComparison.Ordinal);
        Assert.Contains("Pack = 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PackedStorageHasATypedZeroEvenWhenARefinementIsNotDefaultable()
    {
        var owner = HandBuiltModel.Struct("Packet<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var number = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var refined = new RefinedType(number, HandBuiltModel.Node());
        var closed = new ConstructedType(owner, [refined]);

        Assert.StartsWith("default(", DefaultSynthesis.StorageZero(closed), StringComparison.Ordinal);
    }
}
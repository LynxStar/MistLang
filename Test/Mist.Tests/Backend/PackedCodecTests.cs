using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedCodecTests
{
    [Theory]
    [InlineData("Boolean", 1, "bool")]
    [InlineData("Int32", 3, "integer")]
    [InlineData("Single", 32, "float")]
    [InlineData("Double", 64, "double")]
    [InlineData("Decimal", 128, "decimal")]
    public void ValueCodecsUseTypedOperationsWithoutObjectStorage(string name, int bits, string kind)
    {
        var writer = new CSharpWriter();
        _ = new PackedCodecEmitter(writer).Emit(new PackedShape(new HandBuiltModel().Type(name), bits, kind, Signed: name == "Int32"));

        var text = writer.ToString();
        Assert.DoesNotContain("BigInteger", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Reflection", text, StringComparison.Ordinal);
        Assert.DoesNotContain("object", text, StringComparison.Ordinal);
        Assert.Contains(kind == "decimal" ? "stackalloc int[4]" : ".Read(in first, offset,", text, StringComparison.Ordinal);
        Assert.Contains("left == right", text, StringComparison.Ordinal);
        Assert.Contains("value.GetHashCode()", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OrdinaryGenericCodecsAreClosedMethodsInsideOneGenericDeclaration()
    {
        var built = new HandBuiltModel();
        var assembly = built.Model.AddSelfAssembly("Probe");
        var holder = HandBuiltModel.Struct("Holder<>");
        holder.Assembly = assembly;
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        holder.FieldsList.Add(new Field("Item", parameter, default, default) { DeclarationNode = HandBuiltModel.Node(), DeclaringType = holder });
        var owner = HandBuiltModel.Struct("Packet<>");
        owner.Assembly = assembly;
        var argument = DeclarationFragments.Parameter(owner, owner.Scope, "B");
        argument.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Held", new ConstructedType(holder, [argument]), default, default), 0, HandBuiltModel.Node()));
        foreach(var name in new[] { "Byte", "Int32" })
        {
            var number = new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
            _ = built.Interner.GetOrCreateConstructedType(owner, [number]);
        }

        var unit = new CompilationUnit { SourcePath = "probe.mist" };
        unit.Types.AddRange([holder, owner]);
        assembly.CompilationUnits.Add(unit);
        var writer = new CSharpWriter();

        PackedCodecEmitter.Prepare(built.Model);
        PackedCodecEmitter.EmitOwn(holder, writer);

        var text = writer.ToString();
        Assert.Contains("Holder<byte> \u01c0PackedCodec0Read", text, StringComparison.Ordinal);
        Assert.Contains("Holder<int> \u01c0PackedCodec1Read", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Holder__", text, StringComparison.Ordinal);
        Assert.DoesNotContain("static T ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Holder<B>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SignedNarrowReadsExtendTheComponentsSignBit()
    {
        var shape = new PackedShape(new HandBuiltModel().Type("Int32"), 3, "integer", Signed: true);

        var text = PackedScalarEmitter.Read(shape, "first", "7", 7);

        Assert.Contains("<< 61", text, StringComparison.Ordinal);
        Assert.Contains(">> 61", text, StringComparison.Ordinal);
        Assert.Contains("<< 1", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".Read(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnImportedPrivateFieldUsesAnUnsafeAccessorWithItsMetadataName()
    {
        var number = new HandBuiltModel().Type("UInt64");
        var date = new StructType("DateTime", "System", null, null, null) { ClrMetadataName = "System.DateTime" };
        var shape = new PackedShape(date, 64, "struct", Parts: [new PackedPart("_dateData", null, 0, new PackedShape(number, 64, "integer"))]);
        var writer = new CSharpWriter();

        _ = new PackedCodecEmitter(writer).Emit(shape);

        var text = writer.ToString();
        Assert.Contains("UnsafeAccessorKind.Field", text, StringComparison.Ordinal);
        Assert.Contains("Name = \"_dateData\"", text, StringComparison.Ordinal);
        Assert.Contains("extern ref ulong", text, StringComparison.Ordinal);
        Assert.DoesNotContain("GetField", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnImportedGenericFieldRetainsTypeParameterPositionsInItsAccessor()
    {
        var holder = HandBuiltModel.Struct("Holder<>");
        holder.ClrMetadataName = "Probe.Holder`1";
        var parameter = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        holder.ImportedStorage = new StorageLayout(true, [new StorageField("item", parameter)]);
        var number = new HandBuiltModel().Type("Byte");
        var closing = new ConstructedType(holder, [number]);
        var shape = new PackedShape(closing, 8, "struct", Parts: [new PackedPart("item", null, 0, new PackedShape(number, 8, "integer"))]);
        var writer = new CSharpWriter();

        _ = new PackedCodecEmitter(writer).Emit(shape);

        var text = writer.ToString();
        Assert.Contains("Accessor<T>", text, StringComparison.Ordinal);
        Assert.Contains("extern ref T Get(ref", text, StringComparison.Ordinal);
        Assert.Contains("Holder<T> value", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Get<T>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyAnUnnameableImportedStorageTypeRequiresTheFallback()
    {
        var outer = HandBuiltModel.Struct("Outer");
        outer.ClrMetadataName = "Probe.Outer";
        var hidden = new StructType("Hidden", "Probe", outer.Scope, outer, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
            ClrMetadataName = "Probe.Outer+Hidden",
        };
        var number = new PackedShape(new HandBuiltModel().Type("Int32"), 32, "integer", Signed: true);
        var nested = new PackedShape(hidden, 32, "struct", Parts: [new PackedPart("X", null, 0, number)]);
        var shape = new PackedShape(outer, 32, "struct", Parts: [new PackedPart("part", null, 0, nested)]);
        var writer = new CSharpWriter();

        _ = new PackedCodecEmitter(writer).Emit(shape);

        Assert.True(PackedCodecEmitter.NeedsReflection(shape));
        Assert.Contains("PackedReflection", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Outer.Hidden", writer.ToString(), StringComparison.Ordinal);
        hidden.ClrMetadataName = null;
        hidden.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        Assert.False(PackedCodecEmitter.NeedsReflection(shape));
    }

    [Fact]
    public void RepeatedComponentsShareOneCodecDeclaration()
    {
        var shape = new PackedShape(new HandBuiltModel().Type("Int32"), 32, "integer", Signed: true);
        var writer = new CSharpWriter();
        var codecs = new PackedCodecEmitter(writer);

        var first = codecs.Emit(shape);
        var second = codecs.Emit(shape);

        Assert.Equal(first, second);
        Assert.Equal(1, writer.ToString().Split("static int " + first + "Read").Length - 1);
    }

    [Fact]
    public void AnOrdinalEnumMapsStorageIdentityWithoutCallingItsEqualityOperator()
    {
        var number = new HandBuiltModel().Type("Int32");
        var enumeration = HandBuiltModel.Enum("EqualNumbers", number);
        enumeration.MembersList.Add(new EnumMember("A", false, HandBuiltModel.Literal(number, 1L)));
        enumeration.MembersList.Add(new EnumMember("B", true, HandBuiltModel.Literal(number, 1L)));
        var shape = new PackedShape(enumeration, 1, "enum", Variants: [new("A", 0), new("B", 1)], Default: 1);

        var encoded = PackedScalarEmitter.Encode(shape, "value");
        var decoded = PackedScalarEmitter.Read(shape, "first", "0", 0);

        Assert.Contains(".As<", encoded, StringComparison.Ordinal);
        Assert.Contains("ref value", encoded, StringComparison.Ordinal);
        Assert.Contains("^ 0x1UL", encoded, StringComparison.Ordinal);
        Assert.Contains("^ 0x1UL", decoded, StringComparison.Ordinal);
        Assert.DoesNotContain("value ==", encoded, StringComparison.Ordinal);
    }
}
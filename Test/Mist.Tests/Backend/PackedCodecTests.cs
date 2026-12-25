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
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnOperatorUsesItsDeclaredHashWhenAvailable(bool imported, bool declaresHash)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Value");
        owner.ClrMetadataName = imported ? "Probe.Value" : null;
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
            [new Parameter("left", owner), new Parameter("right", owner)], default)
        { DeclaringType = owner });
        if(declaresHash)
        {
            owner.MethodsList.Add(new Method("GetHashCode", built.Type("Int32"), [], default) { DeclaringType = owner });
        }

        var writer = new CSharpWriter();
        _ = new PackedCodecEmitter(writer).Emit(new PackedShape(owner, 0, "struct", Parts: []));

        Assert.Contains(imported || declaresHash ? "return value.GetHashCode();" : "return 0;", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOpenShapeCannotBecomeAZeroWidthCodec(bool nested)
    {
        var owner = HandBuiltModel.Struct("Open<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var open = new PackedShape(parameter, 0, "open");
        var shape = nested ? new PackedShape(owner, 0, "struct", Parts: [new PackedPart("X", null, 0, open)]) : open;

        _ = Assert.Throws<InvalidOperationException>(() => new PackedCodecEmitter(new CSharpWriter()).Emit(shape));
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APrivateArgumentKeepsTheCodecWhereTheClosingCanBeNamed(bool nested)
    {
        var built = new HandBuiltModel();
        var assembly = built.Model.AddSelfAssembly("Probe");
        var enclosing = HandBuiltModel.Struct("Holder<>");
        enclosing.Assembly = assembly;
        var parameter = DeclarationFragments.Parameter(enclosing, enclosing.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var holder = nested ? new StructType("Inner", "Probe", enclosing.Scope, enclosing, null) { Assembly = assembly } : enclosing;
        holder.FieldsList.Add(new Field("Item", parameter, default, default) { DeclarationNode = HandBuiltModel.Node(), DeclaringType = holder });
        var outer = HandBuiltModel.Class("Outer");
        outer.Assembly = assembly;
        var hidden = new StructType("Hidden", "Probe", outer.Scope, outer, null)
        {
            Assembly = assembly,
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        var closed = new ConstructedType(enclosing, [hidden]);
        IMistType component = nested ? new ConstructedType(holder, [], closed) : closed;
        var owner = new StructType("Packet", "Probe", outer.Scope, outer, null) { Assembly = assembly };
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        owner.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Held", component, default, default), 0, HandBuiltModel.Node()));
        var unit = new CompilationUnit { SourcePath = "probe.mist" };
        unit.Types.AddRange([enclosing, holder, outer, hidden, owner]);
        assembly.CompilationUnits.Add(unit);
        PackedCodecEmitter.Prepare(built.Model);
        var declaration = new CSharpWriter();
        PackedCodecEmitter.EmitOwn(holder, declaration);
        var local = new CSharpWriter();

        _ = new PackedCodecEmitter(local).Emit(PackedShape.Of(component));

        Assert.Empty(declaration.ToString());
        var text = local.ToString();
        Assert.Contains("Accessor<T>", text, StringComparison.Ordinal);
        Assert.Contains($"Accessor<{TypeNameEmitter.Emit(hidden)}>.Get(ref value)", text, StringComparison.Ordinal);
        Assert.Contains("extern ref T Get(ref Probe.Holder<T>" + (nested ? ".Inner" : "") + " value)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ANestedCodecMeasuresTheClosedEnclosingParameter()
    {
        var built = new HandBuiltModel();
        var assembly = built.Model.AddSelfAssembly("Probe");
        var outer = HandBuiltModel.Struct("Outer<>");
        outer.Assembly = assembly;
        var parameter = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var inner = new StructType("Inner", "Probe", outer.Scope, outer, null) { Assembly = assembly };
        inner.FieldsList.Add(new Field("X", parameter, default, default) { DeclarationNode = HandBuiltModel.Node(), DeclaringType = inner });
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        outer.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Held", inner, default, default), 0, HandBuiltModel.Node()));
        var number = new StructType("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var closed = built.Interner.GetOrCreateConstructedType(outer, [number]);
        var unit = new CompilationUnit { SourcePath = "probe.mist" };
        unit.Types.AddRange([outer, inner]);
        assembly.CompilationUnits.Add(unit);
        _ = built.Model.RegisterType(outer);
        using var lowering = Backends.CSharpTranspiler.Lowering.UnionSpecialization.Enter(built.Model, new Mist.Common.Diagnostics.DiagnosticBag());
        PackedCodecEmitter.Prepare(built.Model);
        using var substitution = TypeNameEmitter.Substituting(ProgramModel.Construction.Binding.TypeSubstitution.ForReceiver(closed));
        var writer = new CSharpWriter();

        PackedCodecEmitter.EmitOwn(inner, writer);

        Assert.Contains("offset, 32)", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("offset, 0)", writer.ToString(), StringComparison.Ordinal);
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
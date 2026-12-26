using System.Numerics;
using Mist.Backends.CSharpTranspiler;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedEnumEmissionTests
{
    [Theory]
    [InlineData("Byte", 8)]
    [InlineData("SByte", 8)]
    [InlineData("UInt16", 16)]
    [InlineData("Int32", 32)]
    [InlineData("UInt64", 64)]
    public void ACSharpFlagsEnumKeepsItsBackingAndNumbers(string backing, int width)
    {
        var type = Flags(backing, width);
        type.MembersList.Add(new EnumMember("Read", false, HandBuiltModel.Literal(type.UnderlyingType!, 1)) { FlagBits = 1 });
        var writer = new CSharpWriter();

        EnumEmitter.Emit(type, writer, new DiagnosticBag());

        Assert.True(NativeEnum.Holds(type));
        Assert.Contains("[System.Flags]", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("enum Access", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("Read = 1,", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(65)]
    [InlineData(1051)]
    [InlineData(64768)]
    public void AWideEnumUsesContiguousBytesAndBitwiseValueOperators(int width)
    {
        var type = Flags("UInt64", width);
        var bits = BigInteger.One << (width - 1);
        type.MembersList.Add(new EnumMember("High", false, new LiteralExpression(HandBuiltModel.Node(), bits, type.UnderlyingType!)) { FlagBits = bits });
        type.OwnedFlags = bits;
        var writer = new CSharpWriter();

        EnumEmitter.Emit(type, writer, new DiagnosticBag());

        Assert.False(NativeEnum.Holds(type));
        Assert.Contains($"Size = {(width + 7) / 8}", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("operator |", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("operator &", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("operator ^", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("BigInteger", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AThreeByteLengthCannotGrowToANativeFourByteEnum()
    {
        var type = Flags("UInt32", 24);
        type.Packing = new PackedRegion(HandBuiltModel.Node(), true, 3, null);
        var writer = new CSharpWriter();

        EnumEmitter.Emit(type, writer, new DiagnosticBag());

        Assert.False(NativeEnum.Holds(type));
        Assert.Contains("Size = 3", writer.ToString(), StringComparison.Ordinal);
        var shape = new PackedShape(type, 24, "flags");
        Assert.Contains("FromNumberλ", PackedScalarEmitter.Read(shape, "first", "0"), StringComparison.Ordinal);
        Assert.Equal("value.Numberλ()", PackedScalarEmitter.Encode(shape, "value"));
    }

    [Fact]
    public void AGenericFlagCloneUsesAByteStructWithItsTypeParameters()
    {
        var type = Flags("Byte", 8);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        var writer = new CSharpWriter();

        EnumEmitter.Emit(type, writer, new DiagnosticBag());

        Assert.False(NativeEnum.Holds(type));
        Assert.Contains("struct Access<T>", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("IEquatable<Access<T>>", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AWideNewtypeCopiesAtTheUseWithoutPublishingItsPrivateSource()
    {
        var source = Flags("UInt64", 72, "Hidden");
        var clone = Flags("UInt64", 72, "Visible");
        clone.PackedSourceType = source;
        var writer = new CSharpWriter();
        EnumEmitter.Emit(clone, writer, new DiagnosticBag());
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", source));
        var cast = new CastExpression(HandBuiltModel.Node(), value, clone, [], clone);
        var rendered = BodyEmitter.Render(cast, new DiagnosticBag());

        Assert.DoesNotContain("implicit operator Probe.Hidden", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("BitCast<Probe.Hidden, Probe.Visible>(", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void AWideComponentUsesByteChunksInsteadOfAScalarCast()
    {
        var type = Flags("UInt64", 1051);
        var writer = new CSharpWriter();
        var codec = new PackedCodecEmitter(writer);

        _ = codec.Emit(new PackedShape(type, 1051, "wideflags"));

        Assert.Contains("value.Writeλ(i", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("value.Readλ(i)", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("unchecked((ulong)value)", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TextFormattingHasABoundedBodyAsMembersGrow()
    {
        var type = Flags("UInt64", 65);
        for(var i = 0; i < 32; i++)
        {
            type.MembersList.Add(new EnumMember("F" + i, false, null) { FlagBits = BigInteger.One << i });
        }

        var writer = new CSharpWriter();
        EnumEmitter.Emit(type, writer, new DiagnosticBag());
        var emitted = writer.ToString();
        var body = emitted[emitted.IndexOf("public override readonly string ToString()", StringComparison.Ordinal)..];
        Assert.True(body.Length < 700, body);
    }

    private static EnumType Flags(string backing, int width, string name = "Access")
    {
        return new EnumType(name, "Probe", null, null, BindingFragments.At<EnumDeclarationNode>())
        {
            IsFlags = true,
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
            UnderlyingType = new StructType(backing, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } },
            FlagWidth = width,
            Packing = new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), true, null, null),
        };
    }
}
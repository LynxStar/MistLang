using System.Numerics;
using Mist.Generated;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "1")]
public sealed class PackedStorageTests
{
    [Theory]
    [InlineData(0, 7, 3)]
    [InlineData(-4, 3, 3)]
    [InlineData(-5, 3, 4)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 256, 9)]
    public void WidthIsTheSmallestTwosComplementDomain(long low, long high, int bits)
    {
        Assert.Equal(bits, PackedShape.Needed(low, high));
    }

    [Theory]
    [InlineData("Byte", 8)]
    [InlineData("SByte", 8)]
    [InlineData("Int16", 16)]
    [InlineData("UInt16", 16)]
    [InlineData("Int32", 32)]
    [InlineData("UInt32", 32)]
    [InlineData("Int64", 64)]
    [InlineData("UInt64", 64)]
    [InlineData("Boolean", 1)]
    [InlineData("Char", 16)]
    [InlineData("Single", 32)]
    [InlineData("Double", 64)]
    [InlineData("Decimal", 128)]
    public void APrimitiveOwnsAllItsBits(string name, int bits)
    {
        Assert.Equal(bits, PackedShape.Natural("Standard." + name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ASkipNeedsAPositiveLiteral(int width)
    {
        Assert.Contains("whole number literal", PackedStorageAnalyzer.EntryError(new PackedEntry(null, width, HandBuiltModel.Node())), StringComparison.Ordinal);
    }

    [Fact]
    public void AFieldCannotNameAWidth()
    {
        var entry = new PackedEntry(new Field("Flag", Primitive("Boolean"), default, default), 0, HandBuiltModel.Node(), HandBuiltModel.Node());
        Assert.Contains("type decides", PackedStorageAnalyzer.EntryError(entry), StringComparison.Ordinal);
    }

    [Fact]
    public void AReferenceFieldIsRefusedWithItsNameTypeAndReason()
    {
        var entry = new PackedEntry(new Field("Text", HandBuiltModel.Class("Text"), default, default), 0, HandBuiltModel.Node());
        var error = PackedStorageAnalyzer.EntryError(entry);
        Assert.Contains("Text", error, StringComparison.Ordinal);
        Assert.Contains("reference type", error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnconstrainedParameterIsRefused()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var entry = new PackedEntry(new Field("Value", parameter, default, default), 0, HandBuiltModel.Node());
        Assert.Contains("stampable constraint", PackedStorageAnalyzer.EntryError(entry), StringComparison.Ordinal);
    }

    [Fact]
    public void AConstrainedParameterDefersItsWidth()
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        Assert.Null(PackedShape.Of(parameter).Error);
        Assert.Equal("open", PackedShape.Of(parameter).Kind);
    }

    [Fact]
    public void AnOwnershipBearingStructCannotBeCopiedFromPackedStorage()
    {
        var owned = HandBuiltModel.OwnedStruct("Owned");
        owned.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        Assert.Contains("ownership", PackedShape.Of(owned).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ALargeExplicitLengthDoesNotTruncateToANumber()
    {
        var type = HandBuiltModel.Struct("Large");
        var length = BigInteger.One << 80;
        var region = new PackedRegion(HandBuiltModel.Node(), true, length, null);
        type.PackedRegions.Add(region);
        Assert.Equal(length * 8, PackedLayout.Region(type, region).Bits);
    }

    [Fact]
    public void AClosingDiagnosticAnchorsTheWrittenTypeArgument()
    {
        var first = new IntegerLiteralTypeArgumentTypeArgumentNode();
        var second = new IntegerLiteralTypeArgumentTypeArgumentNode();
        var arguments = new TypeArgumentListNode { TypeArgument = first, TypeArguments = [second] };
        var type = new NamedSingleTypeRefSingleTypeRefNode { TypeArgs = arguments };
        Assert.Same(second, PackedStorageAnalyzer.TypeArgumentAt(type, 1));
    }

    private static StructType Primitive(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }
}
using System.Numerics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "1")]
public sealed class PackedEnumDeclarationTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(1, "byte")]
    [InlineData(2, "ushort")]
    [InlineData(4, "uint")]
    [InlineData(8, "ulong")]
    public void StandardLengthsNameTheBackingToUse(int bytes, string backing)
    {
        var type = Flags(bytes * 8, bytes);

        Assert.Contains(backing, PackedEnumAnalyzer.DeclarationError(type), StringComparison.Ordinal);
    }

    [Fact]
    public void LengthAndBackingAreMutuallyExclusive()
    {
        var type = Flags(24, 3);
        type.HasFlagBacking = true;

        Assert.Equal("Write a backing type or a length, rather than both", PackedEnumAnalyzer.DeclarationError(type));
    }

    [Fact]
    public void ANonIntegralBackingIsRefused()
    {
        var type = Flags(0);
        type.HasFlagBacking = true;
        type.UnderlyingType = built.Type("String");

        Assert.Equal("A packed enum's backing type must be a whole number type", PackedEnumAnalyzer.DeclarationError(type));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(1051)]
    public void EachWidthAdmitsItsHighFlagAndRefusesTheNext(int width)
    {
        var type = Flags(width);
        var high = Add(type, "High", BigInteger.One << (width - 1));
        var overflow = Add(type, "Overflow", BigInteger.One << width);

        Assert.Null(PackedEnumAnalyzer.MemberError(type, high));
        Assert.Contains($"needs {width + 1} bits", PackedEnumAnalyzer.MemberError(type, overflow), StringComparison.Ordinal);
    }

    [Fact]
    public void NamedSetsNeedANameForEachSingleFlag()
    {
        var type = Flags(3);
        var both = Add(type, "Both", 3);

        Assert.Contains("flag alone", PackedEnumAnalyzer.MemberError(type, both), StringComparison.Ordinal);
        _ = Add(type, "First", 1);
        _ = Add(type, "Second", 2);
        Assert.Null(PackedEnumAnalyzer.MemberError(type, both));
    }

    [Fact]
    public void CircularAllocationAsksForExplicitValues()
    {
        var type = Flags(3);
        type.FlagAllocationError = BindingFragments.At<EnumMemberNode>();

        Assert.Contains("Write explicit numeric values", PackedEnumAnalyzer.DeclarationError(type), StringComparison.Ordinal);
        type.FlagAllocationError = null;
        Assert.Null(PackedEnumAnalyzer.DeclarationError(type));
    }

    [Fact]
    public void AFlagTheEnumDoesNotOwnContradictsItsOwnValue()
    {
        var type = Flags(2);
        var member = Add(type, "Next", 2);
        type.OwnedFlags = 1;

        Assert.Contains("contradicts itself", PackedEnumAnalyzer.MemberError(type, member), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(100, null)]
    [InlineData(101, "the target's reason")]
    public void ALengthIsJudgedByTheLimitTheTargetSupplied(int bytes, string? reason)
    {
        var type = Flags(1, bytes);
        type.FlagLimit = new FlagLimit(800, "the target's reason");

        Assert.Equal(reason, PackedEnumAnalyzer.DeclarationError(type));
    }

    [Fact]
    public void APackedEnumIsStampableWithoutAMarkedMember()
    {
        var type = Flags(1);

        Assert.True(Stampability.IsStampable(type));
        Assert.True(Defaultability.HasDefault(type));
    }

    [Fact]
    public void DuplicateCheckingKeepsAllTheBitsOfAWideMember()
    {
        var type = Flags(1051);
        var bits = BigInteger.One << 1050;

        Assert.Equal(bits, DeclarationShapeAnalyzer.Constant(new LiteralExpression(HandBuiltModel.Node(), bits, type.UnderlyingType!)));
    }

    private EnumType Flags(int bits, int? bytes = null)
    {
        return new EnumType("Access", "Probe", null, null, BindingFragments.At<EnumDeclarationNode>())
        {
            IsFlags = true,
            UnderlyingType = built.Type("Byte"),
            Packing = new PackedRegion(BindingFragments.At<PackedSpecifierNode>(), true, bytes, null),
            FlagWidth = bits,
        };
    }

    private static EnumMember Add(EnumType type, string name, BigInteger bits)
    {
        var member = new EnumMember(name, false, new LiteralExpression(HandBuiltModel.Node(), bits, type.UnderlyingType!), BindingFragments.At<EnumMemberNode>()) { FlagBits = bits };
        type.MembersList.Add(member);
        type.OwnedFlags |= bits;
        return member;
    }
}
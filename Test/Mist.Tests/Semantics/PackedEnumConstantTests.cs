using System.Numerics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PackedEnumConstantTests
{
    [Theory]
    [InlineData("0", 0)]
    [InlineData("0x8000000000000000", 63)]
    [InlineData("0b100000000", 8)]
    public void LiteralBitsAreUnbounded(string written, int highest)
    {
        PrimaryNode node = written.StartsWith("0x", StringComparison.Ordinal)
            ? new HexLiteralExpressionPrimaryNode { HexLiteral = BindingFragments.Token(written) }
            : written.StartsWith("0b", StringComparison.Ordinal)
                ? new BinaryLiteralExpressionPrimaryNode { BinaryLiteral = BindingFragments.Token(written) }
                : new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token(written) };

        var result = PackedEnumConstants.Read(node, "Access", new Dictionary<string, PackedFlagFormula>(), 4096);

        Assert.NotNull(result);
        Assert.Equal(written == "0" ? BigInteger.Zero : BigInteger.One << highest, result.At(0));
    }

    [Fact]
    public void ComplementUsesTheFinalOwnedMaskAndConsumesNoBits()
    {
        var earlier = new Dictionary<string, PackedFlagFormula> { ["Read"] = PackedFlagFormula.Number(1) };
        var read = new BitwiseNotUnaryNode
        {
            Operand = new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = BindingFragments.Identifier("Read") } },
        };

        var result = PackedEnumConstants.Read(read, "Access", earlier, 4096);

        Assert.NotNull(result);
        Assert.Equal(BigInteger.Zero, result.Used(5));
        Assert.Equal(new BigInteger(4), result.At(5));
        Assert.Equal(BigInteger.One << 1050, result.At((BigInteger.One << 1050) | 1));
    }

    [Fact]
    public void AReferenceDoesNotConsumeNewBits()
    {
        var earlier = new Dictionary<string, PackedFlagFormula> { ["Read"] = PackedFlagFormula.Number(256) };

        var result = PackedEnumConstants.Read(BindingFragments.Identifier("Read"), "Access", earlier, 4096);

        Assert.NotNull(result);
        Assert.Equal(BigInteger.Zero, result.Used(0));
        Assert.Equal(new BigInteger(256), result.At(0));
        Assert.Null(PackedEnumConstants.Read(BindingFragments.Identifier("Later"), "Access", earlier, 4096));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NegationAndLogicalNotAreNotFlagConstants(bool logical)
    {
        var operand = new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("1") } } };
        UnaryNode node = logical ? new LogicalNotUnaryNode { Operand = operand } : new NegateUnaryNode { Operand = operand };

        Assert.Null(PackedEnumConstants.Read(node, "Access", new Dictionary<string, PackedFlagFormula>(), 4096));
    }

    [Theory]
    [InlineData(1, 4095, true)]
    [InlineData(1, 4096, false)]
    [InlineData(2, 4095, false)]
    [InlineData(0, 1_000_000, true)]
    public void AShiftPastTheLimitHasNoValue(int bits, int count, bool isHeld)
    {
        var shifted = PackedFlagFormula.Number(bits).Shifted(PackedFlagFormula.Number(count), true, 4096);

        Assert.Equal(isHeld, shifted.At(0) is not null);
    }

    [Fact]
    public void AShiftDropsTheNumbersPastTheLimitAndKeepsTheRest()
    {
        var shifted = PackedFlagFormula.Number(0b110).Shifted(PackedFlagFormula.Number(6), true, 8);

        Assert.Equal(new BigInteger(0b1000_0000), shifted.Numbers(0));
    }
}
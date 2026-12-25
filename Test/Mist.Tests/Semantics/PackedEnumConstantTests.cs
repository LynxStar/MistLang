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

        var result = PackedEnumConstants.Read(node, "Access", new Dictionary<string, PackedFlagFormula>());

        Assert.NotNull(result);
        Assert.Equal(written == "0" ? BigInteger.Zero : BigInteger.One << highest, result.At(0));
    }

    [Fact]
    public void ComplementUsesTheFinalOwnedMaskAndConsumesNoBits()
    {
        var earlier = new Dictionary<string, PackedFlagFormula> { ["Read"] = new(_ => 1, 1) };
        var read = new BitwiseNotUnaryNode
        {
            Operand = new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = BindingFragments.Identifier("Read") } },
        };

        var result = PackedEnumConstants.Read(read, "Access", earlier);

        Assert.NotNull(result);
        Assert.Equal(BigInteger.Zero, result.Used);
        Assert.Equal(new BigInteger(4), result.At(5));
        Assert.Equal(BigInteger.One << 1050, result.At((BigInteger.One << 1050) | 1));
    }

    [Fact]
    public void AReferenceDoesNotConsumeNewBits()
    {
        var earlier = new Dictionary<string, PackedFlagFormula> { ["Read"] = new(_ => 256, 256) };

        var result = PackedEnumConstants.Read(BindingFragments.Identifier("Read"), "Access", earlier);

        Assert.NotNull(result);
        Assert.Equal(BigInteger.Zero, result.Used);
        Assert.Equal(new BigInteger(256), result.At(0));
        Assert.Null(PackedEnumConstants.Read(BindingFragments.Identifier("Later"), "Access", earlier));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NegationAndLogicalNotAreNotFlagConstants(bool logical)
    {
        var operand = new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("1") } } };
        UnaryNode node = logical ? new LogicalNotUnaryNode { Operand = operand } : new NegateUnaryNode { Operand = operand };

        Assert.Null(PackedEnumConstants.Read(node, "Access", new Dictionary<string, PackedFlagFormula>()));
    }
}
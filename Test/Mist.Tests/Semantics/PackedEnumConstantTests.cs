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
        var node = ParsedSyntax.Postfix(written).Target;

        var result = PackedEnumConstants.Read(node, "Access", new Dictionary<string, PackedFlagFormula>(), 4096);

        Assert.NotNull(result);
        Assert.Equal(written == "0" ? BigInteger.Zero : BigInteger.One << highest, result.At(0));
    }

    [Fact]
    public void ComplementUsesTheFinalOwnedMaskAndConsumesNoBits()
    {
        var earlier = new Dictionary<string, PackedFlagFormula> { ["Read"] = PackedFlagFormula.Number(1) };
        var read = ParsedSyntax.Parse("~Read", MistParser.WithPositions.ParseUnary);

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

        var result = PackedEnumConstants.Read(ParsedSyntax.Postfix("Read").Target, "Access", earlier, 4096);

        Assert.NotNull(result);
        Assert.Equal(BigInteger.Zero, result.Used(0));
        Assert.Equal(new BigInteger(256), result.At(0));
        Assert.Null(PackedEnumConstants.Read(ParsedSyntax.Postfix("Later").Target, "Access", earlier, 4096));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NegationAndLogicalNotAreNotFlagConstants(bool logical)
    {
        var node = ParsedSyntax.Parse(logical ? "!1" : "-1", MistParser.WithPositions.ParseUnary);

        Assert.Null(PackedEnumConstants.Read(node, "Access", new Dictionary<string, PackedFlagFormula>(), 4096));
    }

    public static TheoryData<string, string, int> ParenthesizedOperands { get; } = new()
    {
        { "(R | W) ^ (W | X)", "(R | W) ^ (W | X)", 5 },
        { "(R) ^ (W) ^ X", "(R) ^ (W) ^ X", 7 },
        { "((R | W)) ^ W", "((R | W)) ^ W", 1 },
        { "~(R) ^ W", "~(R) ^ W", 4 },
        { "(R | W) ^ R & X", "((R | W) ^ R & X)", 3 },
        { "3 & (R | W) ^ X", "(3 & (R | W) ^ X)", 7 },
        { "1 << (W) ^ R", "(1 << (W) ^ R)", 5 },
        { "(R | W) ^ R | X", "((R | W) ^ R | X)", 6 },
    };

    [Theory]
    [MemberData(nameof(ParenthesizedOperands))]
    public void AParenthesizedOperandBeforeXorIsAValue(string written, string source, int expected)
    {
        var result = PackedEnumConstants.Read(ParsedSyntax.Expression(source), "Access", Flags(), 4096);

        Assert.True(result is not null, written);
        Assert.Equal(new BigInteger(expected), result.At(7));
    }

    [Fact]
    public void AParenthesizedOperandBeforeMinusOrOfABuiltInTypeIsNotAFlagConstant()
    {
        var minus = ParsedSyntax.Parse("((R) -1 & R)", MistParser.WithPositions.ParseUnary);
        var primitive = ParsedSyntax.Parse("((int) ^ R & R)", MistParser.WithPositions.ParseUnary);

        Assert.Null(PackedEnumConstants.Read(minus, "Access", Flags(), 4096));
        Assert.Null(PackedEnumConstants.Read(primitive, "Access", Flags(), 4096));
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

    private static Dictionary<string, PackedFlagFormula> Flags()
    {
        return new()
        {
            ["R"] = PackedFlagFormula.Number(1),
            ["W"] = PackedFlagFormula.Number(2),
            ["X"] = PackedFlagFormula.Number(4),
        };
    }
}
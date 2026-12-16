using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What a literal fact becomes when it is read at another type (<see cref="LiteralValue.ConvertedTo"/>)
/// or negated (<see cref="LiteralValue.Of"/> over an intrinsic minus). A fact is the exact value the
/// program holds, so a conversion or negation with no exact value in the target type gives none.
/// </summary>
[Trait("Tier", "1")]
public sealed class LiteralValueConversionDecisionTests
{
    private static readonly StructType Int32 = new("Int32", "Standard", null, null, null);

    private static readonly StructType Int64 = new("Int64", "Standard", null, null, null);

    private static readonly StructType Single = new("Single", "Standard", null, null, null);

    private static readonly StructType Double = new("Double", "Standard", null, null, null);

    private static readonly StructType Decimal = new("Decimal", "Standard", null, null, null);

    // `float f = 16777217;` holds the int rounded to the nearest float, 2^24, not the int itself.
    [Fact]
    public void AnIntegerReadAsASingle_IsTheSingleTheProgramHolds()
    {
        var fact = LiteralValue.Of(new LiteralExpression(null!, 16_777_217, Int32))!.ConvertedTo(Single);

        Assert.Equal(new LiteralValue(16_777_216f, "Standard.Single"), fact);
    }

    // `double > 0.5m` reads its decimal bound at double. No implicit conversion takes a decimal to a
    // binary real, and 0.1m has no exact binary value, so a rounded number would not be the bound.
    [Theory]
    [InlineData("Double")]
    [InlineData("Single")]
    public void ADecimalReadAsABinaryReal_HasNoFact(string target)
    {
        var fact = LiteralValue.Of(new LiteralExpression(null!, 0.1m, Decimal))!.ConvertedTo(target == "Double" ? Double : Single);

        Assert.Null(fact);
    }

    // `Small n = -0.5m;` over `decimal <= 0.0m` is proven only if the negation keeps its sign and stays a decimal.
    [Fact]
    public void ANegatedDecimal_KeepsItsTypeAndFlipsItsSign()
    {
        Assert.Equal(new LiteralValue(-0.5m, "Standard.Decimal"), LiteralValue.Of(Negated(new LiteralExpression(null!, 0.5m, Decimal))));
    }

    // `-m` with `m = -9223372036854775808`: +2^63 is no Int64, so the negation names no Int64 value.
    [Fact]
    public void NegatingTheInt64Minimum_HasNoFact()
    {
        Assert.Null(LiteralValue.Of(Negated(new LiteralExpression(null!, long.MinValue, Int64))));
    }

    [Theory]
    [InlineData(int.MinValue, null)]
    [InlineData(int.MinValue + 1, (long)int.MaxValue)]
    [InlineData(-7, 7L)]
    public void NegatingAnInt32_KeepsOnlyResultsThatFit(int operand, long? expected)
    {
        var fact = LiteralValue.Of(Negated(new LiteralExpression(null!, operand, Int32)));
        var expectedFact = expected is { } value ? new LiteralValue(value, Int32.FullyQualifiedName) : null;

        Assert.Equal(expectedFact, fact);
    }

    private static UnaryExpression Negated(Expression operand)
    {
        return new UnaryExpression(null!, UnaryOperatorKind.Negate, operand, operand.Type);
    }
}
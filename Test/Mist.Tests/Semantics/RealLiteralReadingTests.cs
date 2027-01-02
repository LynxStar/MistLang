using System.Globalization;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding.Expressions;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class RealLiteralReadingTests
{
    [Theory]
    [InlineData("1_000.5", 1000.5)]
    [InlineData("2d", 2.0)]
    [InlineData("2D", 2.0)]
    [InlineData("3.14_15f", 3.1415f)]
    [InlineData("3F", 3.0f)]
    [InlineData("1mF", 1.0f)]
    [InlineData("1fD", 1.0)]
    [InlineData(" 1.5 ", 1.5)]
    [InlineData("1e2", 100.0)]
    [InlineData("3.4028235E38F", float.MaxValue)]
    [InlineData("4.9406564584124654e-324", double.Epsilon)]
    [InlineData("1e-999f", 0.0f)]
    public void ARealReadingKeepsItsExactValueAndSelectedType(string lexeme, object expected)
    {
        var (value, type) = LiteralBinder.RealValue(lexeme);

        Assert.Equal(expected, value);
        Assert.Equal(expected.GetType().Name, type.Name);
    }

    [Theory]
    [InlineData("79228162514264337593543950335m", "79228162514264337593543950335")]
    [InlineData("0.1234567890123456789012345678M", "0.1234567890123456789012345678")]
    [InlineData("1_000.2500m", "1000.2500")]
    [InlineData("1dFm", "1")]
    public void DecimalReadingsKeepDecimalPrecisionAndScale(string lexeme, string expected)
    {
        var read = RealLiteralValues.Read(lexeme);

        Assert.Equal(RealLiteralKind.Decimal, read.Kind);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Assert.IsType<decimal>(read.Value));
        Assert.Equal(expected, ((decimal)read.Value).ToString(CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("79228162514264337593543950336.0m", "Decimal")]
    [InlineData("badM", "Decimal")]
    [InlineData("1000000000000000000000000000000000000000F", "Single")]
    [InlineData("badf", "Single")]
    [InlineData("NaNF", "Single")]
    [InlineData("1e999d", "Double")]
    [InlineData("Infinity", "Double")]
    [InlineData("NaN", "Double")]
    [InlineData("bad", "Double")]
    [InlineData("1,5", "Double")]
    public void FailureRetainsTheSelectedTypeWithoutAValue(string lexeme, string expectedType)
    {
        var (value, type) = LiteralBinder.RealValue(lexeme);

        Assert.Null(value);
        Assert.Equal(expectedType, type.Name);
        Assert.Same(expectedType switch
        {
            "Decimal" => WellKnownTypes.Decimal,
            "Single" => WellKnownTypes.Single,
            _ => WellKnownTypes.Double,
        }, type);
    }
}
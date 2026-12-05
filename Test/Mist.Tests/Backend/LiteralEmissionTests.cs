using System.Globalization;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

/// <summary>
/// Tier 1 tests for <see cref="BodyEmitter.EmitLiteral"/>.
/// </summary>
public sealed class LiteralEmissionTests
{
    [Theory]
    [InlineData(0L, "0")]
    [InlineData(42L, "42")]
    [InlineData(2147483647L, "2147483647")]
    [InlineData(-1L, "-1")]
    public void Int32Literal_EmitsWithoutSuffix(long value, string expected)
    {
        var literal = MakeLiteral(value, "Int32");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [InlineData(0L, "0U")]
    [InlineData(100L, "100U")]
    [InlineData(3000000000L, "3000000000U")]
    public void UInt32Literal_EmitsWithUSuffix(long value, string expected)
    {
        var literal = MakeLiteral(value, "UInt32");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [InlineData(0L, "0L")]
    [InlineData(100L, "100L")]
    [InlineData(5000000000L, "5000000000L")]
    [InlineData(-5000000000L, "-5000000000L")]
    public void Int64Literal_EmitsWithLSuffix(long value, string expected)
    {
        var literal = MakeLiteral(value, "Int64");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [InlineData(0L, "0UL")]
    [InlineData(999L, "999UL")]
    [InlineData(5000000000L, "5000000000UL")]
    public void UInt64Literal_EmitsWithULSuffix(long value, string expected)
    {
        var literal = MakeLiteral(value, "UInt64");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [InlineData(2.5f, "2.5f")]
    [InlineData(0f, "0f")]
    [InlineData(-1.5f, "-1.5f")]
    public void FloatLiteral_EmitsWithFSuffix(float value, string expected)
    {
        var literal = MakeLiteral(value, "Single");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [InlineData(3.14, "3.14")]
    [InlineData(0.0, "0.0")]
    [InlineData(100.0, "100.0")]
    [InlineData(1E10, "10000000000.0")]
    public void DoubleLiteral_EmitsWithDecimalPointOrExponent(double value, string expected)
    {
        var literal = MakeLiteral(value, "Double");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(1E+20)]
    [InlineData(1E-07)]
    [InlineData(double.Epsilon)]
    [InlineData(double.MaxValue)]
    public void DoubleLiteral_WhoseShortestFormHasAnExponent_IsAnUnsuffixedDoubleOfTheSameValue(double value)
    {
        var emitted = BodyEmitter.EmitLiteral(MakeLiteral(value, "Double"));

        Assert.Matches($"^{CSharpDoubleLiteral}$", emitted);
        Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(ReadBack(emitted)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void DoubleLiteral_NegativeZero_KeepsItsSign()
    {
        var emitted = BodyEmitter.EmitLiteral(MakeLiteral(-0.0, "Double"));

        Assert.Matches($"^-{CSharpDoubleLiteral}$", emitted);
        Assert.Equal(BitConverter.DoubleToInt64Bits(-0.0), BitConverter.DoubleToInt64Bits(ReadBack(emitted)));
    }

    [Theory]
    [InlineData("99.99", "99.99m")]
    [InlineData("0", "0m")]
    [InlineData("123.456", "123.456m")]
    public void DecimalLiteral_EmitsWithMSuffix(string decimalStr, string expected)
    {
        var value = decimal.Parse(decimalStr);
        var literal = MakeLiteral(value, "Decimal");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void BoolTrue_EmitsTrue()
    {
        var literal = MakeLiteral(true, "Boolean");
        Assert.Equal("true", BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void BoolFalse_EmitsFalse()
    {
        var literal = MakeLiteral(false, "Boolean");
        Assert.Equal("false", BodyEmitter.EmitLiteral(literal));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData('Z', "'Z'")]
    [InlineData('é', "'\\u00e9'")]
    [InlineData('\\', "'\\u005c'")]
    [InlineData('"', "'\\u0022'")]
    [InlineData('\'', "'\\u0027'")]
    [InlineData('\n', "'\\u000a'")]
    [InlineData('\r', "'\\u000d'")]
    [InlineData('\t', "'\\u0009'")]
    [InlineData('\0', "'\\u0000'")]
    public void CharLiteral_EmitsValidCSharp(char value, string expected)
    {
        var literal = MakeLiteral(value, "Char");
        Assert.Equal(expected, BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void StringLiteral_EmitsWithDoubleQuotes()
    {
        var literal = MakeLiteral("hello", "String");
        Assert.Equal("\"hello\"", BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void NullLiteral_EmitsNull()
    {
        var literal = MakeLiteral(null, "Object");
        Assert.Equal("null", BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void UInt32_ExceedingIntMax_RequiresSuffix()
    {
        var literal = MakeLiteral(3000000000L, "UInt32");
        Assert.Equal("3000000000U", BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void Int64_ExceedingIntMax_RequiresSuffix()
    {
        var literal = MakeLiteral(5000000000L, "Int64");
        Assert.Equal("5000000000L", BodyEmitter.EmitLiteral(literal));
    }

    [Fact]
    public void UInt64_ExceedingIntMax_RequiresSuffix()
    {
        var literal = MakeLiteral(5000000000L, "UInt64");
        Assert.Equal("5000000000UL", BodyEmitter.EmitLiteral(literal));
    }

    // The C# real_literal spellings with no f or m suffix, which C# types as double; a minus in front is unary
    // negation, which C# defines to turn 0.0 into -0.0.
    private const string CSharpDoubleLiteral = @"(?:[0-9]*\.[0-9]+(?:[eE][+-]?[0-9]+)?[dD]?|[0-9]+[eE][+-]?[0-9]+[dD]?|[0-9]+[dD])";

    private static double ReadBack(string emitted)
    {
        return double.Parse(emitted, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static LiteralExpression MakeLiteral(object? value, string typeName)
    {
        var type = new ClassType(typeName, "Standard", new Scope(null), null, null!);
        return new LiteralExpression(null!, value, type);
    }
}
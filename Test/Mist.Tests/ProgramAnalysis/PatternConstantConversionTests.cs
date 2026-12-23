using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PatternConstantConversionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("Int32", "Double", 3.5)]
    [InlineData("Int64", "Single", 3.5f)]
    [InlineData("Decimal", "Double", 3.5)]
    [InlineData("Int32", "Int64", 5000000000L)]
    [InlineData("Byte", "Int32", 300)]
    [InlineData("UInt32", "Int32", -1)]
    [InlineData("Char", "Int32", 65)]
    [InlineData("Byte", "Char", 'a')]
    public void AConstantTheNumberCannotRepresentIsRefused(string held, string constant, object value)
    {
        Assert.All(Findings(held, constant, value), finding => Assert.Equal("MIST0197", finding));
    }

    [Theory]
    [InlineData("Byte", "Int32", 255)]
    [InlineData("SByte", "Int32", -128)]
    [InlineData("Int64", "Int32", 5)]
    [InlineData("Int32", "Char", 'a')]
    [InlineData("Decimal", "Int32", 3)]
    [InlineData("Double", "Int64", 5000000000L)]
    [InlineData("Double", "Single", 3.5f)]
    [InlineData("Single", "Double", 3.5)]
    [InlineData("Single", "Int32", 3)]
    public void AConstantTheNumberCanRepresentIsAdmitted(string held, string constant, object value)
    {
        Assert.All(Findings(held, constant, value), Assert.Null);
    }

    [Fact]
    public void APositiveLongConstantReachesAnOptionalUnsignedLong()
    {
        Assert.Null(Finding(Optional("UInt64"), ComparisonKind.Equal, h.Literal(5000000000L, h.Built.Type("Int64"))));
        Assert.Equal("MIST0197", Finding(Optional("UInt64"), ComparisonKind.Equal, h.Literal(-5000000000L, h.Built.Type("Int64"))));
    }

    [Theory]
    [InlineData(100, null)]
    [InlineData(200, "MIST0197")]
    public void AComputedBoundIsJudgedByItsValue(int added, string? expected)
    {
        var bound = new BinaryExpression(HandBuiltModel.Node(), h.Literal(100), BinaryOperatorKind.Add, h.Literal(added), h.Int);

        Assert.Equal(expected, Finding(Optional("Byte"), ComparisonKind.LessThan, bound));
    }

    private IEnumerable<string?> Findings(string held, string constant, object value)
    {
        var bound = h.Literal(value, h.Built.Type(constant));

        return from kind in new[] { ComparisonKind.Equal, ComparisonKind.LessThan }
               from input in new[] { h.Built.Type(held), Optional(held) }
               select Finding(input, kind, bound);
    }

    private IMistType Optional(string held)
    {
        return new UnionType([h.Built.Type(held), h.Built.Type("Void")]);
    }

    private string? Finding(IMistType input, ComparisonKind kind, Expression bound)
    {
        return PatternAnalyzer.ComparisonFinding(h.Compare(input, kind, bound), input, h.Built.Interner)?.Number.Value;
    }
}
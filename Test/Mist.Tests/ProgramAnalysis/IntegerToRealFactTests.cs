using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis.Facts;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandBuiltRefinements;
using static Mist.Tests.ProgramAnalysis.Facts.FactModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class IntegerToRealFactTests
{
    private const long DoubleLimit = 9007199254740992;
    private const long SingleLimit = 16777216;

    // Flow-sensitive-refinement-inference Requirement 7.2: a real takes an integer's facts only while the
    // conversion is exact, which float holds to 2^24, double to 2^53 and decimal for every 64-bit integer.
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int64", "Double", null, null, false)]
    [InlineData("Int64", "Double", -DoubleLimit, DoubleLimit, true)]
    [InlineData("Int64", "Double", -DoubleLimit, DoubleLimit + 1, false)]
    [InlineData("Int64", "Double", -DoubleLimit - 1, DoubleLimit, false)]
    [InlineData("Int64", "Double", DoubleLimit + 1, null, false)]
    [InlineData("Int32", "Double", null, null, true)]
    [InlineData("Int32", "Single", null, null, false)]
    [InlineData("Int32", "Single", -SingleLimit, SingleLimit, true)]
    [InlineData("Int32", "Single", 0L, SingleLimit + 1, false)]
    [InlineData("Int16", "Single", null, null, true)]
    [InlineData("Int64", "Decimal", null, null, true)]
    [InlineData("Int64", "Int64", null, null, true)]
    [InlineData("Double", "Double", null, null, true)]
    public void AnIntegerKeepsItsValueInARealOnlyWithinTheRealsWholeNumbers(string from, string to, long? low, long? high, bool exact)
    {
        var model = new FactModel();
        var source = model.Expressions.Built.Type(from);
        var value = new Value(source, "x", Node());
        var bag = IntegralTypes.Range(source) is { } range ? MakeBag(Fact.In(value, new IntegralSet([range]))) : MakeBag();
        if(low is { } floor)
        {
            bag = bag.Add(Le(floor, (value, -1)));
        }

        if(high is { } ceiling)
        {
            bag = bag.Add(Le(-ceiling, (value, 1)));
        }

        Assert.Equal(exact, Exactness.Converts(source, model.Expressions.Built.Type(to), new Term(value), bag, Limit));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int64", "Double", "initializer", DoubleLimit, null, "MIST0272")]
    [InlineData("Int64", "Double", "assignment", DoubleLimit, null, "MIST0272")]
    [InlineData("Int64", "Double", "product", DoubleLimit, null, "MIST0272")]
    [InlineData("Int32", "Single", "initializer", SingleLimit, null, "MIST0272")]
    [InlineData("Int32", "Single", "assignment", SingleLimit, null, "MIST0272")]
    [InlineData("Int64", "Double", "initializer", 5L, 1000L, null)]
    [InlineData("Int64", "Double", "assignment", 5L, 1000L, null)]
    [InlineData("Int64", "Double", "product", 5L, 1000L, null)]
    [InlineData("Int32", "Double", "initializer", 5L, null, null)]
    [InlineData("Int32", "Single", "initializer", 5L, 1000L, null)]
    [InlineData("Int64", "Decimal", "initializer", DoubleLimit, null, null)]
    public void ARealReadsAnIntegersGuardOnlyThroughAnExactConversion(string from, string to, string form, long above, long? below, string? expected)
    {
        var h = new HandBuiltRefinements();
        var integer = h.Built.Type(from);
        var real = h.Built.Type(to);
        var source = Local(integer, "source");
        var converted = Local(real, "converted");
        var doubled = form == "product";
        var guard = h.Binary(source, BinaryOperatorKind.GreaterThan, h.Literal(above, integer));
        if(below is { } limit)
        {
            guard = h.And(guard, h.Binary(source, BinaryOperatorKind.LessThan, h.Literal(limit, integer)));
        }

        Statement[] taken = form switch
        {
            "assignment" => [Give(converted, Number(h, real, 0)), Evaluate(Assign(Read(converted.Local), source))],
            "product" => [Give(converted, h.Binary(source, BinaryOperatorKind.Multiply, Number(h, real, 2), real))],
            _ => [Give(converted, source)],
        };
        var target = RefinePattern(real, h.Compare(real, ComparisonKind.GreaterThan, Number(h, real, doubled ? above * 2 : above)), "Above");

        var findings = h.Built.Analyze(new RefinementAnalyzer(), Block(If(guard, [.. taken, Need(Read(converted.Local), target)])));

        Assert.Equal(expected, findings.Count == 0 ? null : Assert.Single(findings).Number.Value);
    }

    private static LiteralExpression Number(HandBuiltRefinements h, IMistType real, long value)
    {
        return real.Name switch
        {
            "Single" => h.Literal((float)value),
            "Decimal" => h.Literal((decimal)value),
            _ => h.Literal((double)value),
        };
    }
}
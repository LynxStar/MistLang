using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FiniteCoverageUnreadableProductTests
{
    private static readonly StructType Boolean = new(WellKnownTypes.Boolean.Name, WellKnownTypes.Boolean.Namespace, null, null, null);

    [Fact]
    public void NegatedTupleArmMakesTheSearchAbstain()
    {
        var pair = new TupleType([Boolean, Boolean]);
        var bothTrue = new TuplePattern(HandBuiltModel.Node(), [Constant(true), Constant(true)], pair, null, null);

        var missing = FiniteCoverage.Missing(pair, [bothTrue, new NegatedPattern(HandBuiltModel.Node(), pair, bothTrue)]);

        Assert.Null(missing);
    }

    [Theory]
    [InlineData(false, "((false, _), _)")]
    [InlineData(true, null)]
    public void UnreadableNestedAlternativeMakesTheSearchAbstain(bool withRegexAlternative, string? witness)
    {
        var node = HandBuiltModel.Node();
        var text = new ClassType(WellKnownTypes.String.Name, WellKnownTypes.String.Namespace, null, null, null);
        var inner = new TupleType([Boolean, text]);
        var nested = new TupleType([inner, Boolean]);
        var anyText = new CatchAllPattern(node, text, null);
        Pattern trueFirst = new TuplePattern(node, [Constant(true), anyText], inner, null, null);
        var element = withRegexAlternative
            ? new DisjunctionPattern(node, inner,
                [trueFirst, new TuplePattern(node, [new CatchAllPattern(node, Boolean, null), new RegexPattern(node, text, "[a-z]+")], inner, null, null)])
            : trueFirst;

        var missing = FiniteCoverage.Missing(nested,
            [new TuplePattern(node, [element, new CatchAllPattern(node, Boolean, null)], nested, null, null)]);

        Assert.Equal(witness is null ? null : new[] { witness }, missing);
    }

    private static ComparisonPattern Constant(bool value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(Boolean, value));
    }
}
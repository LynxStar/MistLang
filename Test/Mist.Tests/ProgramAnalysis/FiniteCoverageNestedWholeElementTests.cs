using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FiniteCoverageNestedWholeElementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PatternAcceptingTheWholeInnerTupleCoversEveryInnerValue(bool asTypeTest)
    {
        var node = HandBuiltModel.Node();
        var boolean = new StructType(WellKnownTypes.Boolean.Name, WellKnownTypes.Boolean.Namespace, null, null, null);
        var pair = new TupleType([boolean, boolean]);
        var nested = new TupleType([pair, boolean]);
        var discard = new CatchAllPattern(node, boolean, null);
        Pattern wholeInner = asTypeTest
            ? new TypeTestPattern(node, new TupleType([boolean, boolean]), binding: null)
            : new CatchAllPattern(node, pair, null);

        var missing = FiniteCoverage.Missing(nested,
        [
            new TuplePattern(node, [wholeInner, constant(true)], nested, null, null),
            new TuplePattern(node, [new TuplePattern(node, [constant(true), discard], pair, null, null), constant(false)], nested, null, null),
        ]);

        Assert.NotNull(missing);
        Assert.Equal(["((false, false), false)", "((false, true), false)"], missing.Order(StringComparer.Ordinal));

        ComparisonPattern constant(bool value)
        {
            return new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, value));
        }
    }
}
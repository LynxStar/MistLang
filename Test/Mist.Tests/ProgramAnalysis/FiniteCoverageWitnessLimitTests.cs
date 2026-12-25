using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class FiniteCoverageWitnessLimitTests
{
    [Fact]
    public void ProductTooLargeToSearchFullyStillReportsUncoveredValues()
    {
        const int width = 16;
        var node = HandBuiltModel.Node();
        var boolean = new StructType(WellKnownTypes.Boolean.Name, WellKnownTypes.Boolean.Namespace, null, null, null);
        var flags = new TupleType([.. Enumerable.Repeat<IMistType>(boolean, width)]);
        var lastTrue = new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true));
        var arm = new TuplePattern(node,
            [.. Enumerable.Range(0, width).Select(i => i < width - 1 ? new CatchAllPattern(node, boolean, null) : (Pattern)lastTrue)],
            flags, null, null);

        var missing = FiniteCoverage.Missing(flags, [arm]);

        Assert.NotNull(missing);
        Assert.NotEmpty(missing);
        Assert.Equal(missing.Count, missing.Distinct(StringComparer.Ordinal).Count());
        Assert.All(missing, witness =>
        {
            var values = witness.TrimStart('(').TrimEnd(')').Split(", ");
            Assert.Equal(width, values.Length);
            Assert.Equal("false", values[^1]);
        });
    }
}
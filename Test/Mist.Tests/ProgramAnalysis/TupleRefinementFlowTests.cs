using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class TupleRefinementFlowTests
{
    [Theory]
    [InlineData(1, false, null)]
    [InlineData(-1, false, "MIST0271")]
    [InlineData(1, true, null)]
    [InlineData(-1, true, "MIST0271")]
    public void ARefinedSlotUsesItsElementResultBeforeTheNextElementWrites(int result, bool assigns, string? diagnostic)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0, "Positive");
        var local = Local(h.Int, "n");
        var read = Read(local.Local);
        Expression first = assigns ? Assign(read, h.Literal(result)) : read;
        var next = Assign(Read(local.Local), h.Literal(-result));
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [first, next], [null, null], new TupleType([h.Int, h.Int]));
        var body = HandBuiltModel.Block(Give(local, h.Literal(assigns ? -result : result)), Need(literal, new TupleType([positive, h.Int])));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        Assert.Equal(diagnostic, findings.SingleOrDefault()?.Number.Value);
    }
}
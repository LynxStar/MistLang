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

    [Theory]
    [InlineData(0, false, "Int16", null)]
    [InlineData(0, false, "String", "MIST0271")]
    [InlineData(1, false, "String", null)]
    [InlineData(0, true, "Int16", null)]
    public void AUnionTupleSlotChecksAnyReachableRefinement(int value, bool useShortLocal, string plain, string? diagnostic)
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Built.Type("Byte"), ComparisonKind.GreaterThan, 0, "PositiveByte");
        var shortType = h.Built.Type("Int16");
        var union = h.Built.Interner.GetOrCreateUnionType([positive, h.Built.Type(plain)]);
        var local = Local(shortType);
        Expression element = useShortLocal ? local : h.Literal(value);
        var literal = new TupleLiteralExpression(HandBuiltModel.Node(), [h.Literal(1), element], [null, null],
            new TupleType([h.Int, element.Type]));
        var body = HandBuiltModel.Block(Give(local, h.Literal(value, shortType)), Need(literal, new TupleType([h.Int, union])));

        var findings = h.Built.Analyze(new RefinementAnalyzer(), body);

        Assert.Equal(diagnostic, findings.SingleOrDefault()?.Number.Value);
    }
}
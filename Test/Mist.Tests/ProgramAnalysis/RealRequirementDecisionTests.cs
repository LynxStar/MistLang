using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.ProgramAnalysis.Facts.FactModel;
using Comparison = Mist.ProgramAnalysis.Facts.Fact;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RealRequirementDecisionTests
{
    private readonly FactValues symbols = new();
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ADecimalSetStatesEachEndpointOpenOrClosedAsItIs(bool includesLow, bool includesHigh)
    {
        var h = new HandBuiltRefinements();
        var real = h.Built.Type("Decimal");
        var x = symbols.Create(real, "x", HandBuiltModel.Node());
        var set = Decimal(includesLow ? ComparisonKind.GreaterThanOrEqual : ComparisonKind.GreaterThan, 0.5m, real)
            .And(Decimal(includesHigh ? ComparisonKind.LessThanOrEqual : ComparisonKind.LessThan, 2m, real));

        var atLeastLow = new Comparison(Term(1, (x, -2)), includesLow ? Relation.LessThanOrEqual : Relation.LessThan);
        var atMostHigh = new Comparison(Term(-2, (x, 1)), includesHigh ? Relation.LessThanOrEqual : Relation.LessThan);
        var belowLow = new Comparison(Term(-1, (x, 2)), includesLow ? Relation.LessThan : Relation.LessThanOrEqual);
        var aboveHigh = new Comparison(Term(2, (x, -1)), includesHigh ? Relation.LessThan : Relation.LessThanOrEqual);

        Assert.Equal<Alternative>([new Alternative([atLeastLow, atMostHigh])], RealFacts.Within(set, new Term(x)));
        Assert.Equal<Alternative>([new Alternative([belowLow]), new Alternative([aboveHigh])], RealFacts.Denial(set, new Term(x)));
    }

    [Theory]
    [InlineData("Single")]
    [InlineData("Double")]
    [InlineData("Decimal")]
    public void EveryValueIsOutsideAnEmptyRealSetAndNoneIsInside(string type)
    {
        var real = new HandBuiltRefinements().Built.Type(type);
        var kind = RealRequirement.KindOf(real)!.Value;
        var x = symbols.Create(real, "x", HandBuiltModel.Node());

        Assert.Equal<Alternative>([Alternative.Empty], RealFacts.Denial(RealSet.Nothing(kind), new Term(x)));
        Assert.Empty(RealFacts.Within(RealSet.Nothing(kind), new Term(x))!);
    }

    [Fact]
    public void AnInfinityIsStatedOnlyThroughAFiniteRunThatReachesTheLargestValue()
    {
        var h = new HandBuiltRefinements();
        var x = symbols.Create(h.Double, "x", HandBuiltModel.Node());
        var single = h.Built.Type("Single");
        var s = symbols.Create(single, "s", HandBuiltModel.Node());
        var aboveOne = RealSet.Compare(RealKind.Double, ComparisonKind.GreaterThan, Literal(1.0, h.Double))!;
        var gapBelowInfinity = aboveOne.And(RealSet.Exactly(RealKind.Double, Literal(double.MaxValue, h.Double))!.Not());
        var gapAboveNegativeInfinity = RealSet.Compare(RealKind.Single, ComparisonKind.LessThanOrEqual, Literal(0f, single))!
            .And(RealSet.Exactly(RealKind.Single, Literal(-float.MaxValue, single))!.Not());
        var onlyInfinity = RealSet.Exactly(RealKind.Double, Literal(double.PositiveInfinity, h.Double))!;

        Assert.True(gapBelowInfinity.IncludesPositiveInfinity);
        Assert.False(gapBelowInfinity.Contains(Literal(double.MaxValue, h.Double)));
        Assert.True(gapAboveNegativeInfinity.IncludesNegativeInfinity);
        Assert.Null(RealFacts.Denial(gapBelowInfinity, new Term(x)));
        Assert.Null(RealFacts.Within(gapBelowInfinity, new Term(x)));
        Assert.Null(RealFacts.Denial(gapAboveNegativeInfinity, new Term(s)));
        Assert.Null(RealFacts.Within(gapAboveNegativeInfinity, new Term(s)));
        Assert.Null(RealFacts.Denial(onlyInfinity, new Term(x)));
        Assert.Null(RealFacts.Within(onlyInfinity, new Term(x)));
        Assert.Equal<Alternative>([new Alternative([Le(-1, (x, 1))])], RealFacts.Denial(aboveOne, new Term(x)));
    }

    [Fact]
    public void ATypeTestAgainstAnUnreadableRealTypeIsUnknown()
    {
        var h = new HandBuiltRefinements();
        var positive = h.Compare(h.Double, ComparisonKind.GreaterThan, 0.0);
        var symbolic = h.Refine(h.Double, ComparisonKind.LessThan, HandBuiltRefinements.Local(h.Double, "limit"));
        var refused = h.Refine(h.Double, ComparisonKind.Equal, "text");

        Assert.True(Comparability.IsRefused(refused));
        Assert.Null(RealRequirement.OfType(refused));
        foreach(var narrowed in new[] { symbolic, refused })
        {
            Assert.Null(RealRequirement.Of(new TypeTestPattern(HandBuiltModel.Node(), narrowed, null), RealKind.Double));
            Assert.Null(RealRequirement.Of(new TypeTestPattern(HandBuiltModel.Node(), narrowed, null, refinement: positive), RealKind.Double));
        }
    }

    private static RealSet Decimal(ComparisonKind kind, decimal bound, IMistType type)
    {
        return RealSet.Compare(RealKind.Decimal, kind, Literal(bound, type))!;
    }

    private static LiteralValue Literal(object value, IMistType type)
    {
        return new LiteralValue(value, type.FullyQualifiedName);
    }
}
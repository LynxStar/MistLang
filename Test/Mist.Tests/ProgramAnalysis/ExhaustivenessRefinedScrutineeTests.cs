using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExhaustivenessRefinedScrutineeTests
{
    private readonly HandBuiltRefinements built = new();

    [Theory]
    [InlineData("partitioned-inside-its-bounds", "")]
    [InlineData("tested-by-its-own-type", "")]
    [InlineData("gap-inside-its-bounds", "5")]
    [InlineData("bool-with-its-one-value", "")]
    [InlineData("enum-with-every-variant-it-admits", "")]
    [InlineData("enum-missing-a-variant-it-admits", "Green")]
    [InlineData("tuple-element-partitioned-inside-its-bounds", "")]
    [InlineData("tuple-element-with-a-gap-inside-its-bounds", "(5, _)")]
    [InlineData("symbolic-bound-with-a-relational-arm", "0")]
    public void ARefinedScrutineeIsReportedOnlyForValuesItMayHold(string caseName, string witnesses)
    {
        Assert.Equal(witnesses, string.Join(", ", ExhaustivenessAnalyzer.Missing(Switch(caseName))!));
    }

    private SwitchExpression Switch(string caseName)
    {
        var integer = built.Int;
        var boolean = built.Bool;
        var small = built.Refine(integer, ComparisonKind.LessThan, 10L, "Small");
        var yes = built.Refine(boolean, ComparisonKind.Equal, true, "Yes");
        var above = HandBuiltRefinements.RefinePattern(integer, built.Compare(integer, ComparisonKind.GreaterThan, HandBuiltRefinements.Local(integer, "floor")), "Above");
        var color = new EnumType("Color", "Probe", new Scope(null), null, new EnumDeclarationNode()) { UnderlyingType = integer };
        var red = EnumRefinementModel.Member(color, "Red", HandBuiltModel.Literal(integer, 1L));
        var green = EnumRefinementModel.Member(color, "Green", HandBuiltModel.Literal(integer, 2L));
        var blue = EnumRefinementModel.Member(color, "Blue", HandBuiltModel.Literal(integer, 3L));
        var cool = HandBuiltRefinements.RefinePattern(color, new NegatedPattern(HandBuiltModel.Node(), color, built.Compare(color, ComparisonKind.Equal, red)), "Cool");
        var pair = built.Built.Interner.GetOrCreateTupleType([small, boolean]);
        var low = Bound(ComparisonKind.LessThan, 5L);
        var high = new ConjunctionPattern(HandBuiltModel.Node(), integer, [Bound(ComparisonKind.GreaterThanOrEqual, 5L), Bound(ComparisonKind.LessThan, 10L)]);

        return caseName switch
        {
            "partitioned-inside-its-bounds" => Over(small, low, high),
            "tested-by-its-own-type" => Over(small, new TypeTestPattern(HandBuiltModel.Node(), small, null, refinement: small.Predicate)),
            "gap-inside-its-bounds" => Over(small, low, Bound(ComparisonKind.GreaterThan, 5L)),
            "bool-with-its-one-value" => Over(yes, built.Compare(boolean, ComparisonKind.Equal, true)),
            "enum-with-every-variant-it-admits" => Over(cool, built.Compare(color, ComparisonKind.Equal, green), built.Compare(color, ComparisonKind.Equal, blue)),
            "enum-missing-a-variant-it-admits" => Over(cool, built.Compare(color, ComparisonKind.Equal, red), built.Compare(color, ComparisonKind.Equal, blue)),
            "tuple-element-partitioned-inside-its-bounds" => Over(pair, First(pair, low), First(pair, high)),
            "tuple-element-with-a-gap-inside-its-bounds" => Over(pair, First(pair, low)),
            "symbolic-bound-with-a-relational-arm" => Over(above, Bound(ComparisonKind.GreaterThan, 10L)),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };
    }

    private ComparisonPattern Bound(ComparisonKind kind, long value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), built.Int, kind, HandBuiltModel.Literal(built.Int, value));
    }

    private TuplePattern First(IMistType pair, Pattern element)
    {
        return new TuplePattern(HandBuiltModel.Node(), [element, new CatchAllPattern(HandBuiltModel.Node(), built.Bool, null)], pair, null, null);
    }

    private SwitchExpression Over(IMistType scrutinee, params Pattern[] patterns)
    {
        return new SwitchExpression(
            HandBuiltModel.Node(),
            HandBuiltModel.Literal(scrutinee),
            [.. patterns.Select(pattern => new SwitchArm(HandBuiltModel.Node(), pattern, null, built.Literal("result")))],
            built.String);
    }
}
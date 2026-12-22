using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExhaustivenessUnboundedElementTests
{
    private readonly HandBuiltRefinements built = new();

    [Theory]
    [InlineData("one-constant", "(_, _)")]
    [InlineData("constants-in-a-disjunction", "(_, _)")]
    [InlineData("real-constant", "(_, _)")]
    [InlineData("unsigned-constant", "(_, _)")]
    [InlineData("unknown-constant", "(_, _)")]
    [InlineData("constant-then-the-rest-for-one-value", "(_, false)")]
    [InlineData("nested-constant", "((_, _), _)")]
    [InlineData("optional-tuple-with-a-constant", "(string, bool)")]
    public void ConstantsOfAnUnboundedElementLeaveItsOtherValuesMissing(string caseName, string witnesses)
    {
        Assert.Equal(witnesses, string.Join(", ", ExhaustivenessAnalyzer.Missing(Switch(caseName)) ?? []));
    }

    [Theory]
    [InlineData("constant-then-the-rest-for-every-value")]
    [InlineData("constant-and-its-negation")]
    [InlineData("constant-in-a-disjunction-with-an-unreadable-operand")]
    [InlineData("constants-of-a-refined-string")]
    [InlineData("constants-of-a-newtype-over-a-finite-type")]
    [InlineData("constants-of-a-type-parameter")]
    public void AnElementTheArmsCoverOrMayCoverIsNotReported(string caseName)
    {
        Assert.Null(ExhaustivenessAnalyzer.Finding(Switch(caseName)));
    }

    private SwitchExpression Switch(string caseName)
    {
        var text = built.String;
        var boolean = built.Bool;
        var unsigned = built.Built.Type("UInt64");
        var code = built.Regex("a|b", "Code");
        var flag = HandBuiltModel.Newtype("Flag", boolean);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var pair = Pair(text);
        var outer = Pair(pair);
        var optional = built.Built.Interner.GetOrCreateUnionType([pair, built.Built.Type("Void")]);
        var a = Equal(text, "a");
        var either = new DisjunctionPattern(HandBuiltModel.Node(), text, [a, Equal(text, "b")]);
        var other = new NegatedPattern(HandBuiltModel.Node(), text, a);
        var absent = new TypeTestPattern(HandBuiltModel.Node(), built.Built.Type("Void"), null) { TestsAbsence = true };

        return caseName switch
        {
            "one-constant" => Over(pair, Tuple(pair, a)),
            "constants-in-a-disjunction" => Over(pair, Tuple(pair, either)),
            "real-constant" => Constants(built.Double, 1.0),
            "unsigned-constant" => Constants(unsigned, 1UL),
            "unknown-constant" => Constants(UnknownType.Instance, "a"),
            "constant-then-the-rest-for-one-value" => Over(pair, Tuple(pair, a), Tuple(pair, Any(text), Equal(boolean, true))),
            "nested-constant" => Over(outer, Tuple(outer, Tuple(pair, a))),
            "optional-tuple-with-a-constant" => Over(optional, Tuple(pair, a), absent),
            "constant-then-the-rest-for-every-value" => Over(pair, Tuple(pair, a), Tuple(pair, Any(text), Equal(boolean, true)), Tuple(pair, Any(text), Equal(boolean, false))),
            "constant-and-its-negation" => Over(pair, Tuple(pair, a), Tuple(pair, other)),
            "constant-in-a-disjunction-with-an-unreadable-operand" => Over(pair, Tuple(pair, new DisjunctionPattern(HandBuiltModel.Node(), text, [a, other]))),
            "constants-of-a-refined-string" => Constants(code, "a", "b"),
            "constants-of-a-newtype-over-a-finite-type" => Constants(flag, true, false),
            "constants-of-a-type-parameter" => Constants(parameter, true, false),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };
    }

    private SwitchExpression Constants(IMistType element, params object[] values)
    {
        var pair = Pair(element);

        return Over(pair, [.. values.Select(value => Tuple(pair, Equal(element, value)))]);
    }

    private IMistType Pair(IMistType first)
    {
        return built.Built.Interner.GetOrCreateTupleType([first, built.Bool]);
    }

    private TuplePattern Tuple(IMistType type, Pattern first, Pattern? second = null)
    {
        return new TuplePattern(HandBuiltModel.Node(), [first, second ?? Any(built.Bool)], type, null, null);
    }

    private static CatchAllPattern Any(IMistType type)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, null);
    }

    private static ComparisonPattern Equal(IMistType type, object value)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, HandBuiltModel.Literal(type, value));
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
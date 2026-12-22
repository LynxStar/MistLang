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
    [InlineData("optional-string-constant", "(string, _)")]
    [InlineData("optional-string-constants-in-a-disjunction", "(string, _)")]
    [InlineData("optional-real-constant", "(double, _)")]
    [InlineData("optional-unsigned-constant", "(ulong, _)")]
    [InlineData("optional-constant-then-the-rest-for-one-value", "(string, false)")]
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
    [InlineData("optional-constant-then-its-type")]
    [InlineData("optional-constant-then-the-rest-for-every-value")]
    [InlineData("optional-constant-and-its-negation")]
    [InlineData("constants-of-an-optional-refined-string")]
    [InlineData("constant-of-a-union-wider-than-an-optional")]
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
        var optional = Union(pair);
        var a = Equal(text, "a");
        var either = new DisjunctionPattern(HandBuiltModel.Node(), text, [a, Equal(text, "b")]);
        var other = new NegatedPattern(HandBuiltModel.Node(), text, a);
        var absent = new TypeTestPattern(HandBuiltModel.Node(), built.Built.Type("Void"), null) { TestsAbsence = true };
        var maybe = Pair(Union(text));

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
            "optional-string-constant" => Over(maybe, Tuple(maybe, a), Tuple(maybe, absent)),
            "optional-string-constants-in-a-disjunction" => Over(maybe, Tuple(maybe, either), Tuple(maybe, absent)),
            "optional-real-constant" => OrAbsent(built.Double, 1.0),
            "optional-unsigned-constant" => OrAbsent(unsigned, 1UL),
            "optional-constant-then-the-rest-for-one-value" => Over(maybe, Tuple(maybe, a), Tuple(maybe, absent), Tuple(maybe, Any(text), Equal(boolean, true))),
            "optional-constant-then-its-type" => Over(maybe, Tuple(maybe, a), Tuple(maybe, Is(text)), Tuple(maybe, absent)),
            "optional-constant-then-the-rest-for-every-value" => Over(
                maybe, Tuple(maybe, a), Tuple(maybe, absent), Tuple(maybe, Any(text), Equal(boolean, true)), Tuple(maybe, Any(text), Equal(boolean, false))),
            "optional-constant-and-its-negation" => Over(maybe, Tuple(maybe, a), Tuple(maybe, other)),
            "constants-of-an-optional-refined-string" => OrAbsent(code, "a", "b"),
            "constant-of-a-union-wider-than-an-optional" => Wider(a, absent),
            _ => throw new ArgumentOutOfRangeException(nameof(caseName)),
        };
    }

    private SwitchExpression Constants(IMistType element, params object[] values)
    {
        var pair = Pair(element);

        return Over(pair, [.. values.Select(value => Tuple(pair, Equal(element, value)))]);
    }

    private SwitchExpression OrAbsent(IMistType element, params object[] values)
    {
        var pair = Pair(Union(element));

        return Over(pair, [.. values.Select(value => Tuple(pair, Equal(element, value))), Tuple(pair, Is(built.Built.Type("Void")))]);
    }

    private SwitchExpression Wider(Pattern constant, Pattern absent)
    {
        var pair = Pair(Union(built.String, built.Int));

        return Over(pair, Tuple(pair, constant), Tuple(pair, Is(built.Int)), Tuple(pair, absent));
    }

    private IMistType Union(params IMistType[] present)
    {
        return built.Built.Interner.GetOrCreateUnionType([.. present, built.Built.Type("Void")]);
    }

    private static TypeTestPattern Is(IMistType type)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), type, null);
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
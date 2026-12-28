using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

public sealed class ExhaustivenessDecisionTests
{
    private readonly HandBuiltModel built = new();
    private IMistType Int => built.Type("Int32");
    private IMistType Bool => built.Type("Boolean");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("binding")]
    [InlineData("discard")]
    [InlineData("type")]
    [InlineData("disjunction")]
    [InlineData("both-values")]
    public void AnArmSetThatCoversEverything_IsExhaustive(string shape)
    {
        var integer = HandBuiltRefinements.Local(Int);
        var flag = HandBuiltRefinements.Local(Bool);
        var binding = new LocalVariable("n", Int);
        var input = shape switch
        {
            "binding" => Switch(integer, new CatchAllPattern(Node(), Int, binding)),
            "discard" => Switch(integer, new CatchAllPattern(Node(), Int, null)),
            "type" => Switch(integer, new TypeTestPattern(Node(), Int, binding, Int)),
            "disjunction" => Switch(flag, new DisjunctionPattern(Node(), Bool, [Value(true), Value(false)])),
            "both-values" => Switch(flag, Value(true), Value(false)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.Null(ExhaustivenessAnalyzer.Finding(input));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnUnguardedTupleCoversTheCasesLeftByAGuardedBinding()
    {
        var tuple = built.Interner.GetOrCreateTupleType([Bool, Bool]);
        var a = new LocalVariable("a", Bool);
        var b = new LocalVariable("b", Bool);
        TuplePattern pair(LocalVariable? first, LocalVariable? second)
        {
            return new TuplePattern(Node(), [new CatchAllPattern(Node(), Bool, first), new CatchAllPattern(Node(), Bool, second)], tuple, null, null);
        }

        var input = new SwitchExpression(Node(), HandBuiltRefinements.Local(tuple),
        [
            new SwitchArm(Node(), pair(a, b), new LocalReferenceExpression(Node(), a), Literal(Int, 1)),
            new SwitchArm(Node(), pair(null, null), null, Literal(Int, 2)),
        ], Int);

        Assert.Null(ExhaustivenessAnalyzer.Finding(input));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AUnionWithEveryConstituentTested_IsExhaustive()
    {
        var text = built.Type("String");
        var union = new UnionType([Int, text]);
        var input = Switch(HandBuiltRefinements.Local(union),
            new TypeTestPattern(Node(), Int, new LocalVariable("n", Int), Int) { UnionInput = union },
            new TypeTestPattern(Node(), text, new LocalVariable("s", text), text) { UnionInput = union });

        Assert.Null(ExhaustivenessAnalyzer.Finding(input));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TestingOneUnionConstituentLeavesTheOtherReachable()
    {
        var text = built.Type("String");
        var union = new UnionType([Int, text]);
        var first = new TypeTestPattern(Node(), Int, new LocalVariable("n", Int), Int) { UnionInput = union };
        var second = new TypeTestPattern(Node(), text, new LocalVariable("s", text), text) { UnionInput = union };

        Assert.Null(PatternAnalyzer.ArmFinding([first], second, union, built.Interner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnEnumWithEveryVariantMatched_IsExhaustive()
    {
        var color = Enum("Color", Int);
        color.MembersList.AddRange([new EnumMember("Red", false, null), new EnumMember("Green", false, null), new EnumMember("Blue", false, null)]);
        ComparisonPattern variant(string name)
        {
            return new ComparisonPattern(Node(), color, ComparisonKind.Equal, new MemberAccessExpression(Node(), Literal(color), name, color));
        }

        var input = Switch(HandBuiltRefinements.Local(color), variant("Red"), variant("Green"), variant("Blue"));

        Assert.Null(ExhaustivenessAnalyzer.Finding(input));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AScrutineeThatAlreadyFailed_IsNotReportedAgain(bool guarded)
    {
        var n = new LocalVariable("n", Int);
        var arm = guarded
            ? new SwitchArm(Node(), new TypeTestPattern(Node(), Int, n, Int),
                new BinaryExpression(Node(), new LocalReferenceExpression(Node(), n), BinaryOperatorKind.GreaterThan, Literal(Int, 0), Bool), Literal(Int, 2))
            : new SwitchArm(Node(), new ComparisonPattern(Node(), Int, ComparisonKind.Equal, Literal(Int, 1)), null, Literal(Int, 2));
        var input = new SwitchExpression(Node(), new ErrorExpression(Node()), [arm], Int);

        Assert.Empty(built.Analyze(new ExhaustivenessAnalyzer(), input));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AFindingDeepInsideAnExpressionIsReached()
    {
        var b = new LocalVariable("b", Bool);
        var n = new LocalVariable("n", Int);
        var inner = new SwitchExpression(Node(55), HandBuiltRefinements.Local(Bool),
            [new SwitchArm(Node(), Value(true), null, new LocalReferenceExpression(Node(), n))], Int);
        var middle = new SwitchExpression(Node(30), HandBuiltRefinements.Local(Int),
            [new SwitchArm(Node(), new CatchAllPattern(Node(), Int, n), null, inner)], Int);
        var outer = new SwitchExpression(Node(20), new LocalReferenceExpression(Node(), b),
            [new SwitchArm(Node(), Value(true), null, middle), new SwitchArm(Node(), Value(false), null, Literal(Int, 0))], Int);
        var text = new InterpolatedStringExpression(Node(), [new InterpolatedStringHole(outer)], built.Type("String"));
        var lambda = new LambdaExpression(Node(), [b], text, null, false, new FunctionType([Bool], text.Type));

        var finding = Assert.Single(built.Analyze(new ExhaustivenessAnalyzer(), lambda));
        Assert.Equal("MIST0148", finding.Number.Value);
        Assert.Equal(56, finding.Position().Start.Column);
        Assert.Contains("false", finding.Message, StringComparison.Ordinal);
    }

    private SwitchExpression Switch(Expression value, params Pattern[] patterns)
    {
        return new SwitchExpression(Node(), value, [.. patterns.Select(p => new SwitchArm(Node(), p, null, Literal(Int, 1)))], Int);
    }

    private ComparisonPattern Value(bool value)
    {
        return new ComparisonPattern(Node(), Bool, ComparisonKind.Equal, Literal(Bool, value));
    }
}
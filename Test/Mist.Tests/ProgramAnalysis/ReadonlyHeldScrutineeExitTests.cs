using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A temporary scrutinee no arm binds ends at the switch's exit (ownership-v3 Requirement 10.6), so its Drop is a
/// call the enclosing readonly member makes (readonly-contexts Requirement 11.7).
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyHeldScrutineeExitTests
{
    private const string Refused = "MIST0257: Cannot call 'Drop' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver.";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("call", "type-test")]
    [InlineData("call", "discard")]
    [InlineData("selection", "type-test")]
    public void AnUnboundTemporaryScrutineesDropIsOneExitDropAtTheScrutinee(string scrutinee, string arm)
    {
        var choice = Choose(scrutinee, arm);

        var exit = Assert.Single(LocalLifetimes.ReleaseEffects(new FlowGraphs(), HandBuiltModel.Block(Return(choice)), member: null));

        Assert.Same(choice.Scrutinee, exit.Holder);
        Assert.Equal("matched temporary", exit.Name);
        Assert.Same(choice.Scrutinee.Node, exit.At);
    }

    [Theory]
    [InlineData("call", "binding")]
    [InlineData("local", "type-test")]
    public void AScrutineeAnArmTakesOrALocalOwnsIsNotEndedByTheSwitchItself(string scrutinee, string arm)
    {
        var choice = Choose(scrutinee, arm);

        var exits = LocalLifetimes.ReleaseEffects(new FlowGraphs(), HandBuiltModel.Block(Return(choice)), member: null);

        Assert.DoesNotContain(exits, exit => ReferenceEquals(exit.At, choice.Scrutinee.Node));
    }

    [Fact]
    public void ATemporaryHasOneReleaseWithAnOwnerForEachPathThroughTheMatch()
    {
        var choice = Choose("call", "binding");
        var body = HandBuiltModel.Block(Return(choice));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);
        var scope = BodyWalker.ScopeNodes(body).ToHashSet(ReferenceEqualityComparer.Instance);

        var release = plan.MatchedReleases([choice], [], scope);

        Assert.Same(choice.Scrutinee, Assert.Single(release.ByHolder).Key);
        Assert.Collection(release.Alternatives,
            bound => Assert.Same(choice.Arms[0].Pattern.Binding, bound.Holder),
            unbound => Assert.Same(choice.Scrutinee, unbound.Holder));
        Assert.All(release.Alternatives, path => Assert.Same(choice.Arms[0].Pattern.Node, path.At));
    }

    [Theory]
    [InlineData("type-test")]
    [InlineData("binding")]
    public void AReadonlyMemberIsRefusedOnceForTheScrutineeItsSwitchEnds(string arm)
    {
        Assert.Equal([Refused], Reported(arm, isReadonly: true));
        Assert.Empty(Reported(arm, isReadonly: false));
    }

    [Theory]
    [InlineData("call", "type-test", true)]
    [InlineData("call", "discard", true)]
    [InlineData("call", "type-binding", false)]
    [InlineData("local", "type-test", false)]
    public void AnIsTestEndsTheTemporaryItsPatternLeavesUnowned(string scrutinee, string pattern, bool ends)
    {
        var test = Test(scrutinee, pattern);

        var exits = LocalLifetimes.ReleaseEffects(new FlowGraphs(), HandBuiltModel.Block(Return(test)), member: null);

        Assert.Equal(ends ? ["matched temporary"] : [], exits.Where(exit => ReferenceEquals(exit.At, test.Scrutinee.Node)).Select(exit => exit.Name));
    }

    [Theory]
    [InlineData("type-test")]
    [InlineData("type-binding")]
    public void AReadonlyMemberIsRefusedOnceForTheTemporaryItsIsTestEnds(string pattern)
    {
        Assert.Equal([Refused], Reported(Test("call", pattern), isReadonly: true));
        Assert.Empty(Reported(Test("call", pattern), isReadonly: false));
    }

    [Theory]
    [InlineData("while", "binding", false)]
    [InlineData("while", "property-binding", false)]
    [InlineData("while", "type-binding", false)]
    [InlineData("while-and", "binding", false)]
    [InlineData("for", "binding", false)]
    [InlineData("for", "property-binding", false)]
    [InlineData("while-or", "binding", true)]
    [InlineData("for-step", "binding", true)]
    [InlineData("while", "type-test", true)]
    [InlineData("while", "property", true)]
    [InlineData("for", "property", true)]
    public void AReadonlyMemberIsRefusedOnceWhereverItsLoopEndsTheTemporary(string loop, string pattern, bool atScrutinee)
    {
        var test = Test("call", pattern);
        var body = HandBuiltModel.Block(Loop(loop, test));

        var ended = Assert.Single(LocalLifetimes.ReleaseEffects(new FlowGraphs(), body, member: null).Select(exit => exit.At).Distinct());

        Assert.Same(atScrutinee ? test.Scrutinee.Node : test.Pattern.Node, ended);
        Assert.Equal([Refused], Reported(body, isReadonly: true));
        Assert.Empty(Reported(body, isReadonly: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnIsTestOfAPropagatedPayloadEndsItOnceWithTheTemporaryResultThatHoldsIt(bool isTemporary)
    {
        var shapes = new ResultModel();
        var carrying = shapes.Result(f.Token, shapes.Text);
        Expression result = isTemporary
            ? f.Call(new Method("Made", carrying, [], new MemberModifiers { IsStatic = true, IsReadonly = true }) { DeclaringType = f.Sink })
            : Ref(new LocalVariable("r", carrying));
        var test = new IsPatternExpression(HandBuiltModel.Node(), shapes.Propagate(result, shapes.Result(shapes.Integer, shapes.Text)), Written("type-test"), f.Boolean);

        var exits = LocalLifetimes.ReleaseEffects(new FlowGraphs(), HandBuiltModel.Block(Return(test)), member: null);

        Assert.Equal(isTemporary ? ["propagated result"] : [], exits.Select(exit => exit.Name));
    }

    private List<string> Reported(string arm, bool isReadonly)
    {
        return Reported(Choose("call", arm), isReadonly);
    }

    private List<string> Reported(Expression returned, bool isReadonly)
    {
        return Reported(HandBuiltModel.Block(Return(returned)), isReadonly);
    }

    private List<string> Reported(Block body, bool isReadonly)
    {
        var peek = new Method("Peek", f.Int32, [], new MemberModifiers { IsReadonly = isReadonly })
        {
            Body = body,
            DeclaringType = f.Box,
        };

        return [.. f.Model.Analyze(new ReadonlyAnalyzer(), peek.Body, owner: f.Box, member: peek).Select(finding => $"{finding.Number.Value}: {finding.Message}")];
    }

    private IsPatternExpression Test(string scrutinee, string pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), Matched(scrutinee), Written(pattern), f.Boolean);
    }

    private Statement Loop(string loop, IsPatternExpression test)
    {
        var body = HandBuiltModel.Block();
        return loop switch
        {
            "for" => new ForStatement(null, test, null, body),
            "for-step" => new ForStatement(null, f.Condition(), test, body),
            "while-and" => new WhileStatement(joined(BinaryOperatorKind.LogicalAnd), body),
            "while-or" => new WhileStatement(joined(BinaryOperatorKind.LogicalOr), body),
            _ => new WhileStatement(test, body),
        };

        BinaryExpression joined(BinaryOperatorKind kind)
        {
            return new BinaryExpression(HandBuiltModel.Node(), test, kind, f.Condition(), f.Boolean);
        }
    }

    private SwitchExpression Choose(string scrutinee, string arm)
    {
        return new SwitchExpression(HandBuiltModel.Node(), Matched(scrutinee),
            [
                new SwitchArm(HandBuiltModel.Node(), Written(arm), null, HandBuiltModel.Literal(f.Int32, 1L)),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, HandBuiltModel.Literal(f.Int32, 0L)),
            ], f.Int32);
    }

    private Expression Matched(string scrutinee)
    {
        var make = new Method("Make", f.Token, [], new MemberModifiers { IsStatic = true, IsReadonly = true }) { DeclaringType = f.Sink };
        return scrutinee switch
        {
            "selection" => f.Selected("switch", f.Call(make), f.Call(make)),
            "local" => Ref(f.Local("source", f.Token, OwnershipKind.Owned)),
            _ => f.Call(make),
        };
    }

    private Pattern Written(string pattern)
    {
        return pattern switch
        {
            "discard" => new CatchAllPattern(HandBuiltModel.Node(), f.Token, null),
            "binding" => new CatchAllPattern(HandBuiltModel.Node(), f.Token, f.Local("bound")),
            "property" => PatternFragments.Members(f.Token, null),
            "property-binding" => PatternFragments.Members(f.Token, f.Local("bound")),
            "type-binding" => new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("bound")),
            _ => new TypeTestPattern(HandBuiltModel.Node(), f.Token, null),
        };
    }
}
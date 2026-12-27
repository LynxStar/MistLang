using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Semantics;

public sealed class PatternBindingSiteKindTests
{
    private readonly LifetimeFragments f = new();

    private readonly LocalVariable source;

    public PatternBindingSiteKindTests()
    {
        source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AForLoopFindsItsConditionInTheLoopAndItsStepInTheStep()
    {
        var condition = Moving("current");
        var step = Moving("next");
        var loop = new ForStatement(null, condition, step, HandBuiltModel.Block());

        var sites = Bindings(guardCanFail: true).Sites(loop).ToList();

        Assert.Equal(2, sites.Count);
        Assert.Same(loop, Assert.Single(sites, site => ReferenceEquals(site.Test, condition)).Scope);
        Assert.Same(step, Assert.Single(sites, site => ReferenceEquals(site.Test, step)).Scope);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Tier", "1")]
    public void AGuardedArmResumesOnlyWhenItsGuardCanFail(bool guardCanFail)
    {
        var first = Arm(Plain("first"), f.Condition());
        var last = Arm(Plain("last"), null);

        var sites = Bindings(guardCanFail).Sites(Return(Switch(first, last))).ToList();

        Assert.Collection(sites,
            site =>
            {
                Assert.Same(first, site.Test);
                Assert.Equal(guardCanFail, site.SwitchCustody);
                Assert.Equal(guardCanFail, site.ResumesOnFailure);
            },
            site =>
            {
                Assert.Same(last, site.Test);
                Assert.Equal(guardCanFail, site.SwitchCustody);
                Assert.False(site.ResumesOnFailure);
            });
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AGuardedArmThatMovesTheScrutineeNeverResumes()
    {
        var plain = Arm(Plain("kept"), f.Condition());
        var moving = Arm(new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("moved", f.Token, OwnershipKind.Owned)) { MovesScrutinee = true }, f.Condition());
        var discard = Arm(new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null);

        var sites = Bindings(guardCanFail: true).Sites(Return(Switch(plain, moving, discard))).ToList();

        Assert.Collection(sites,
            site =>
            {
                Assert.Same(plain, site.Test);
                Assert.True(site.SwitchCustody);
                Assert.True(site.ResumesOnFailure);
            },
            site =>
            {
                Assert.Same(moving, site.Test);
                Assert.True(site.SwitchCustody);
                Assert.False(site.ResumesOnFailure);
            });
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachMovingPatternInABodyIsFoundOnceAtItsNearestScope()
    {
        var outer = Moving("outer");
        var inner = Moving("inner");
        var loop = new WhileStatement(inner, HandBuiltModel.Block());
        var branch = new IfStatement(outer, HandBuiltModel.Block(loop), null);
        var expressed = Moving("expressed");
        var expressionLambda = new LambdaExpression(HandBuiltModel.Node(), [], expressed, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Boolean));
        var returned = Moving("returned");
        var nestedReturn = Return(returned);
        var blockLambda = new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(nestedReturn), false, f.Model.Interner.GetOrCreateFunctionType([], f.Boolean));
        var result = Moving("result");
        var arm = Arm(Plain("bound"), null, result);
        var body = HandBuiltModel.Block(
            Declare(source, f.New(1)),
            branch,
            Declare(f.Local("viaResult", expressionLambda.Type), expressionLambda),
            Declare(f.Local("viaBody", blockLambda.Type), blockLambda),
            Return(Switch(arm)));
        var bindings = Bindings(guardCanFail: true);

        var found = BodyWalker.DescendantsAndSelf(body).SelectMany(bindings.Sites).ToList();

        Assert.Equal(6, found.Count);
        AssertFound(found, outer, branch);
        AssertFound(found, inner, loop);
        AssertFound(found, expressed, expressed);
        AssertFound(found, returned, nestedReturn);
        AssertFound(found, arm, arm);
        AssertFound(found, result, arm);
    }

    private static void AssertFound(List<MovingPatternSite> found, object test, object scope)
    {
        _ = Assert.Single(found, site => ReferenceEquals(site.Test, test) && ReferenceEquals(site.Scope, scope));
    }

    private PatternBindings Bindings(bool guardCanFail)
    {
        return new PatternBindings(new FlowGraphs(), _ => guardCanFail, type => ReferenceEquals(type, f.Token), _ => null);
    }

    private IsPatternExpression Moving(string name)
    {
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local(name, f.Token, OwnershipKind.Owned)) { MovesScrutinee = true };
        return new IsPatternExpression(HandBuiltModel.Node(), Ref(source), pattern, f.Boolean);
    }

    private TypeTestPattern Plain(string name)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local(name));
    }

    private SwitchArm Arm(Pattern pattern, Expression? guard, Expression? result = null)
    {
        return new SwitchArm(HandBuiltModel.Node(), pattern, guard, result ?? HandBuiltModel.Literal(f.Int32, 1));
    }

    private SwitchExpression Switch(params SwitchArm[] arms)
    {
        return new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Make), arms, arms[0].Result.Type);
    }
}
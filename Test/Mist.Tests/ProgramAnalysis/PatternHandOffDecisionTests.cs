using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PatternHandOffDecisionTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("Move", false, true)]
    [InlineData("Write", false, true)]
    [InlineData("Exchange", false, true)]
    [InlineData("SlotBorrow", false, true)]
    [InlineData("Borrow", false, false)]
    [InlineData("Borrow", true, true)]
    [InlineData("Read", true, false)]
    [InlineData("View", false, false)]
    [InlineData("Freeze", false, false)]
    public void AnActionHandsOffWhatChangesTheBindingItself(string action, bool structure, bool handsOff)
    {
        Assert.Equal(handsOff, PatternBindings.HandsOff(Enum.Parse<OwnershipFlow.Action>(action), structure ? f.Margin : f.Engine));
    }

    [Theory]
    [InlineData("a moving test", true)]
    [InlineData("a test of a temporary", true)]
    [InlineData("a test of a held local", false)]
    [InlineData("a moving test of a value that is not owned", false)]
    public void ABindingOwnsByItsRoleWhenItMovesOrTestsATemporary(string shape, bool owns)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var binding = Local("t", shape.Contains("not owned", StringComparison.Ordinal) ? f.Int32 : f.Engine);
        Expression scrutinee = shape == "a test of a temporary" ? New(f.Engine) : Ref(x);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding) { MovesScrutinee = shape.StartsWith("a moving", StringComparison.Ordinal) };
        var site = Assert.Single(PatternBindings.Sites([new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"))]));

        Assert.Equal(owns, PatternBindings.OwnedByRole(site, _ => null));
    }

    [Theory]
    [InlineData("the branch", true)]
    [InlineData("the condition", false)]
    [InlineData("the arm's result", true)]
    [InlineData("the arm's guard", false)]
    [InlineData("after a test no branch guards", false)]
    public void AUseIsInsideTheRegionTheBindingIsEnteredAt(string where, bool entered)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var t = Local("t", f.Engine);
        var use = Ref(t);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Engine, t) { MovesScrutinee = true };
        Statement statement = where switch
        {
            "the branch" => new IfStatement(Test(Ref(x), pattern), HandBuiltModel.Block(Run(use)), null),
            "the condition" => new IfStatement(Logical(Test(Ref(x), pattern), use), HandBuiltModel.Block(), null),
            "after a test no branch guards" => Run(Logical(Test(Ref(x), pattern), use)),
            _ => Run(new SwitchExpression(HandBuiltModel.Node(), Ref(x),
                [new SwitchArm(HandBuiltModel.Node(), pattern, where == "the arm's guard" ? use : null, where == "the arm's result" ? use : HandBuiltModel.Literal(f.Int32, 1))], f.Int32)),
        };
        var root = HandBuiltModel.Block(statement);
        var site = Assert.Single(PatternBindings.Sites(BodyWalker.DescendantsAndSelf(root)));

        Assert.Equal(entered, PatternBindings.Entered(site, use, OwnershipAnalyzer.Parents(root)));
    }

    [Fact]
    public void EachRegionListsTheBindingsItEntersInOrder()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var y = Local("y", f.Engine, OwnershipKind.Owned);
        var t = Local("t", f.Engine);
        var u = Local("u", f.Engine);
        var lent = Local("lent", f.Engine);
        var then = HandBuiltModel.Block();
        var condition = Logical(Logical(Test(Ref(x), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, t) { MovesScrutinee = true }),
            Test(Ref(y), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, lent))), Test(Ref(y), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, u) { MovesScrutinee = true }));

        var entries = PatternBindings.Entries(HandBuiltModel.Block(new IfStatement(condition, then, null)));

        Assert.Equal([t, u], Assert.Single(entries).Value);
        Assert.Same(then, Assert.Single(entries).Key);
    }

    [Theory]
    [InlineData("a later type test", true)]
    [InlineData("a later bare catch-all", false)]
    [InlineData("a later named catch-all", true)]
    [InlineData("the last arm", false)]
    public void ALaterArmTestsTheValueUnlessItIsABareCatchAll(string later, bool tested)
    {
        var first = Arm(new TypeTestPattern(HandBuiltModel.Node(), f.Engine, null));
        SwitchArm[] arms = later switch
        {
            "a later type test" => [first, Arm(new TypeTestPattern(HandBuiltModel.Node(), f.Engine, Local("u", f.Engine)))],
            "a later bare catch-all" => [first, Arm(new CatchAllPattern(HandBuiltModel.Node(), f.Engine, null))],
            "a later named catch-all" => [first, Arm(new CatchAllPattern(HandBuiltModel.Node(), f.Engine, Local("v", f.Engine)))],
            _ => [first],
        };

        Assert.Equal(tested, SwitchTests.TestedAfter(new SwitchExpression(HandBuiltModel.Node(), New(f.Engine), arms, f.Int32), first));
    }

    [Theory]
    [InlineData("in the guard", true)]
    [InlineData("in the result", false)]
    [InlineData("in a lambda in the guard", false)]
    public void OnlyWhatTheGuardItselfEvaluatesIsInTheGuard(string where, bool guarded)
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var use = Ref(x);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], use, null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Engine));
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, null),
            where switch { "in the guard" => use, "in a lambda in the guard" => lambda, _ => null }, where == "in the result" ? use : HandBuiltModel.Literal(f.Int32, 1));
        var choice = new SwitchExpression(HandBuiltModel.Node(), New(f.Engine), [arm], f.Int32);

        Assert.Equal(guarded, SwitchTests.GuardOf(use, OwnershipAnalyzer.Parents(HandBuiltModel.Block(Run(choice)))) is var (found, foundArm)
            && ReferenceEquals(found, choice) && ReferenceEquals(foundArm, arm));
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    public void AGuardEndsATestedValueOnlyByHandingOffWhatALaterArmTests(bool handsOff, bool tested, bool later, bool ends)
    {
        var first = Arm(new TypeTestPattern(HandBuiltModel.Node(), f.Engine, null));
        SwitchArm[] arms = later ? [first, Arm(new TypeTestPattern(HandBuiltModel.Node(), f.Engine, null))] : [first];

        Assert.Equal(ends, SwitchTests.Ends(new SwitchExpression(HandBuiltModel.Node(), New(f.Engine), arms, f.Int32), first, handsOff, tested));
    }

    private SwitchArm Arm(Pattern pattern)
    {
        return new SwitchArm(HandBuiltModel.Node(), pattern, null, HandBuiltModel.Literal(f.Int32, 1));
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"));
    }

    private BinaryExpression Logical(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalAnd, right, f.Model.Type("Boolean"));
    }
}
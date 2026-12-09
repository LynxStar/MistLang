using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

/// <summary>
/// Where a moving pattern in a switch arm makes its move (ownership-v3 Requirement 10.3 and 10.6): at the
/// scrutinee, unless its arm has a guard that can fail after the match, when the move is the arm's, through
/// every combinator between the pattern and the arm.
/// </summary>
[Trait("Tier", "2")]
public sealed class UsesTableGuardedMovingPatternTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;
    private readonly LocalVariable g;

    public UsesTableGuardedMovingPatternTests()
    {
        u = p.U;
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void AnUnguardedArmsMovingPatternMovesAtTheScrutineeAndAGuardedArmsMovesAtTheArm()
    {
        var plain = Test(u.Gauge, u.Local("n", u.Gauge), moves: true);
        var held = Test(u.Gauge, u.Local("m", u.Gauge), moves: true);
        var unguarded = Arm(plain, One());
        var guarded = Arm(held, One(), Check());
        var open = Switch(UsesFragments.Ref(g), u.F.Int32, unguarded, Arm(Any(u.Gauge), One()));
        var closed = Switch(UsesFragments.Ref(g), u.F.Int32, guarded, Arm(Any(u.Gauge), One()));

        var atMatch = u.At(plain, open, FlowStepKind.Run);
        var atArm = u.At(held, closed, FlowStepKind.Run);

        Assert.Equal(["g:Move"], UsesFragments.Uses(atMatch));
        Assert.Same(open.Scrutinee, Assert.Single(Assert.Single(atMatch).Uses).At);
        Assert.Equal(["g:Move"], UsesFragments.Uses(atArm));
        Assert.Same(guarded, Assert.Single(Assert.Single(atArm).Uses).At);
    }

    [Fact]
    public void AMovingPatternInAConjunctionNestedInAGuardedArmsConjunctionMovesAtTheArm()
    {
        var moving = Test(u.Gauge, u.Local("n", u.Gauge), moves: true);
        var inner = new ConjunctionPattern(HandBuiltModel.Node(), u.Gauge, [Test(u.Gauge), moving]);
        var arm = Arm(new ConjunctionPattern(HandBuiltModel.Node(), u.Gauge, [Test(u.Gauge), inner]), One(), Check());
        var switched = Switch(UsesFragments.Ref(g), u.F.Int32, arm, Arm(Any(u.Gauge), One()));

        var run = u.At(moving, switched, FlowStepKind.Run);

        Assert.Equal(["g:Move"], UsesFragments.Uses(run));
        Assert.Same(arm, Assert.Single(Assert.Single(run).Uses).At);
    }

    // The binder refuses a name under 'or' or 'not', so these arms come only from a program already refused,
    // but the analysis still runs over it and its later arms' reports still name the guarded arm.
    [Fact]
    public void AMovingPatternUnderAGuardedArmsDisjunctionOrNegationMovesAtTheArm()
    {
        var union = new UnionType([u.Gauge, u.F.Int32]);
        var x = u.Local("x", union);
        var either = Test(u.Gauge, moves: true);
        var negated = Test(u.Gauge, moves: true);
        var disjunction = Arm(new DisjunctionPattern(HandBuiltModel.Node(), union, [Test(u.F.Int32), either]), One(), Check());
        var negation = Arm(new NegatedPattern(HandBuiltModel.Node(), union, negated), One(), Check());

        var underOr = u.At(either, Switch(UsesFragments.Ref(x), u.F.Int32, disjunction, Arm(Any(union), One())), FlowStepKind.Run);
        var underNot = u.At(negated, Switch(UsesFragments.Ref(x), u.F.Int32, negation, Arm(Any(union), One())), FlowStepKind.Run);

        Assert.Equal(["x:Move"], UsesFragments.Uses(underOr));
        Assert.Same(disjunction, Assert.Single(Assert.Single(underOr).Uses).At);
        Assert.Equal(["x:Move"], UsesFragments.Uses(underNot));
        Assert.Same(negation, Assert.Single(Assert.Single(underNot).Uses).At);
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(u.F.Int32, 1L);
    }

    private InvocationExpression Check()
    {
        return UsesFragments.Call(u.Static("Check", p.Boolean), null);
    }
}
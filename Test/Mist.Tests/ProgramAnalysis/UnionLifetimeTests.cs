using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class UnionLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AUnionLocalHoldingALinearMemberIsReleasedAtScopeExit()
    {
        var u = f.Local("u", f.TokenOrText);
        var m = f.Local("m", f.Optional(f.Token));
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), Declare(m, f.New(2)));

        Assert.Equal([LifetimeRelease.AtExit, LifetimeRelease.AtExit], [Release(body, u), Release(body, m)]);
    }

    [Fact]
    public void AMoveOfTheWholeUnionElidesItsRelease()
    {
        var u = f.Local("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), Run(f.Call(take, Ref(u))));

        Assert.Equal(LifetimeRelease.None, Release(body, u));
    }

    [Fact]
    public void AConditionalMoveOfTheUnionGuardsItsRelease()
    {
        var u = f.Local("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), f.If(HandBuiltModel.Block(Run(f.Call(take, Ref(u))))));

        Assert.Equal(LifetimeRelease.Guarded, Release(body, u));
    }

    [Fact]
    public void AMovingPatternHandsThePayloadToItsVariableForTheBranch()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), then));
        var plan = LocalLifetimes.Plan(body);

        Assert.Same(t, Assert.Single(plan.Bound[then]));
        Assert.Same(u, plan.Taken[t].Holder);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Equal(LifetimeRelease.Guarded, Release(body, u));
    }

    [Fact]
    public void AMovingPatternWhosePayloadIsMovedOnOwesNothingAtItsEnd()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var passed = Ref(t);
        var then = HandBuiltModel.Block(Run(f.Call(f.Take, passed)));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), then)));

        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(t));
        Assert.Empty(plan.MarksAfter(passed));
    }

    [Fact]
    public void AnAssignmentToTheHolderInsideTheBranchEndsNothing()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var refill = Assign(u, f.New(9));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), HandBuiltModel.Block(Run(refill)))));

        Assert.Null(plan.Replaced(refill));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
    }

    [Fact]
    public void AMovingPatternThatEndsAConjunctionStillTakesThePayload()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Both(f.Condition(), f.Moving(Ref(u), t)), then)));

        Assert.Same(t, Assert.Single(plan.Bound[then]));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
    }

    /// <summary>
    /// A match that a later test can still turn away takes the payload only where the branch is entered, so the holder
    /// keeps its release under its flag; a test no branch guards takes it as it matches.
    /// </summary>
    [Theory]
    [InlineData("first of a conjunction")]
    [InlineData("in a disjunction")]
    public void AMovingPatternThatMayMatchWithoutEnteringTheBranchTakesThePayloadWhereItIsEntered(string position)
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var moving = f.Moving(Ref(u), t);
        var then = HandBuiltModel.Block();
        var condition = position == "in a disjunction" ? f.Either(f.Condition(), moving) : f.Both(moving, f.Condition());
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(condition, then));
        var plan = LocalLifetimes.Plan(body);

        Assert.Same(t, Assert.Single(plan.Bound[position == "in a disjunction" ? moving : then]));
        Assert.Equal(LifetimeRelease.Guarded, Release(body, u));
    }

    [Fact]
    public void AMovingPatternInASwitchArmTakesThePayloadInItsArm()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var q = f.Local("q", f.Int32);
        var taking = new SwitchArm(HandBuiltModel.Node(), f.Moving(Ref(u), t).Pattern, null, HandBuiltModel.Literal(f.Int32, 1));
        var otherwise = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), Declare(q, new SwitchExpression(HandBuiltModel.Node(), Ref(u), [taking, otherwise], f.Int32)));
        var plan = LocalLifetimes.Plan(body);

        Assert.Same(t, Assert.Single(plan.Bound[taking]));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Equal(LifetimeRelease.Guarded, Release(body, u));
    }

    [Fact]
    public void ALendingPatternElidesNothing()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Lending(Ref(u), t), then));

        Assert.Empty(LocalLifetimes.Plan(body).Bound);
        Assert.Equal(LifetimeRelease.AtExit, Release(body, u));
    }

    [Fact]
    public void ATemporaryScrutineeIsHeldByItsStatementUntilItsVariableTakesIt()
    {
        var t = f.Local("t");
        var kept = f.Local("kept");
        var make = f.Making("Open", f.TokenOrText);
        var lent = f.Call(make);
        var moved = f.Call(make);
        var passed = Ref(kept);
        var lending = When(f.Lending(lent, t), HandBuiltModel.Block());
        var moving = When(f.Moving(moved, kept), HandBuiltModel.Block(Run(f.Call(f.Take, passed))));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(lending, moving));

        Assert.Equal([lent], LentValues.Once(lending));
        Assert.Equal([moved], LentValues.Once(moving));
        Assert.Same(kept, Assert.Single(plan.Bound[moving.ThenBranch]));
        Assert.Same(moved, plan.Taken[kept].Holder);
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(kept));
        Assert.Empty(plan.MarksAfter(passed));
    }

    [Fact]
    public void ASelectionMayMoveEachHolderItReads()
    {
        var a = f.Local("a");
        var b = f.Local("b");
        var m = f.Local("m", f.Optional(f.Token));
        var x = f.Local("x");
        var y = f.Local("y");
        var fromA = Ref(a);
        var fromM = Ref(m);
        var body = HandBuiltModel.Block(
            Declare(a, f.New(1)), Declare(b, f.New(2)), Declare(m, f.New(3)),
            Declare(x, f.Selected("switch", fromA, Ref(b))), Declare(y, f.Selected("coalesce", fromM, f.New(4))));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal([LifetimeRelease.Guarded, LifetimeRelease.Guarded, LifetimeRelease.Guarded], [Release(body, a), Release(body, b), Release(body, m)]);
        Assert.Equal([new LifetimeMark(a, Owned: false)], plan.MarksAfter(fromA));
        Assert.Equal([new LifetimeMark(m, Owned: false)], plan.MarksAfter(fromM));
    }

    [Fact]
    public void AUnionOfAnAffineAndARelevantMemberIsTrackedAsLinear()
    {
        var r = f.Local("r", new UnionType([f.Shared, f.Once]));
        var body = HandBuiltModel.Block(Declare(r, f.New(1, f.Shared)));

        Assert.True(LocalLifetimes.IsTracked(r.Type));
        Assert.Equal(LifetimeRelease.AtExit, Release(body, r));
    }

    [Fact]
    public void AWithOverAUnionOfAnAffineMemberReleasesItsBinding()
    {
        var a = f.Local("a", new UnionType([f.Text, f.Once]));
        var scope = With(f.Call(f.Making("OpenOnce", a.Type)), HandBuiltModel.Block(), a);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(scope));

        Assert.Equal<(object?, LifetimeRelease)?>((a, LifetimeRelease.AtExit), plan.ReleaseAt(scope));
    }

    [Fact]
    public void AnOwnedUnionParameterIsReleasedUnlessMovedOn()
    {
        var kept = Owned("u", f.TokenOrText);
        var passed = Owned("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);
        var keeping = f.Function("Keep", HandBuiltModel.Block(), kept);
        var passing = f.Function("Pass", HandBuiltModel.Block(Run(f.Call(take, Ref(passed)))), passed);

        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(keeping.Body!, keeping).ReleaseOf(kept));
        Assert.Equal(LifetimeRelease.None, LocalLifetimes.Plan(passing.Body!, passing).ReleaseOf(passed));
    }

    [Fact]
    public void AnAssignmentOverAValueTheHolderStillOwnsEndsIt()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var union = Assign(u, f.New(2));
        var direct = Assign(t, f.New(4));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), Run(union), Declare(t, f.New(3)), Run(direct)));

        Assert.Equal<(object?, LifetimeRelease)?>((u, LifetimeRelease.AtExit), plan.Replaced(union));
        Assert.Equal<(object?, LifetimeRelease)?>((t, LifetimeRelease.AtExit), plan.Replaced(direct));
    }

    [Fact]
    public void AnAssignmentOverAValueThatMayHaveMovedEndsItUnderTheFlag()
    {
        var u = f.Local("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);
        var assignment = Assign(u, f.New(2));
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), f.If(HandBuiltModel.Block(Run(f.Call(take, Ref(u))))), Run(assignment));

        Assert.Equal<(object?, LifetimeRelease)?>((u, LifetimeRelease.Guarded), LocalLifetimes.Plan(body).Replaced(assignment));
        Assert.Equal(LifetimeRelease.Guarded, Release(body, u));
    }

    [Fact]
    public void AnAssignmentOverAMovedValueEndsNothing()
    {
        var t = f.Local("t");
        var assignment = Assign(t, f.New(2));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(f.Take, Ref(t))), Run(assignment)));

        Assert.Null(plan.Replaced(assignment));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void AnAssignmentThatMayStoreTheHoldersOwnValueEndsItUnderTheFlagItsArmClears(string selection)
    {
        var t = f.Local("t");
        var kept = Ref(t);
        var assignment = Assign(t, f.Selected(selection, kept, f.New(2)));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Run(assignment)));

        Assert.Equal<(object?, LifetimeRelease)?>((t, LifetimeRelease.Guarded), plan.Replaced(assignment));
        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(kept));
    }

    [Fact]
    public void AnAssignmentInsideAnExpressionEndsTheOldValue()
    {
        var t = f.Local("t");
        var r = f.Local("r");
        var inner = Assign(t, f.New(2));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Declare(r, inner)));

        Assert.Equal<(object?, LifetimeRelease)?>((t, LifetimeRelease.AtExit), plan.Replaced(inner));
    }

    private static LifetimeRelease Release(Block body, LocalVariable local)
    {
        return LocalLifetimes.Plan(body).ReleaseOf(BodyWalker.DescendantsAndSelf(body)
            .OfType<LocalDeclarationStatement>()
            .Single(declaration => ReferenceEquals(declaration.Local, local)));
    }
}
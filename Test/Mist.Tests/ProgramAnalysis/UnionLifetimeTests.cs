using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;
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
    public void AMovingPatternReleasesThePayloadWhereItsBranchEnds()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), then));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal<(object, LifetimeRelease)?>((u, LifetimeRelease.AtExit), plan.ReleaseAt(then));
        Assert.Equal(LifetimeRelease.Guarded, Release(body, u));
    }

    [Fact]
    public void AMovingPatternWhosePayloadIsMovedOnReleasesNothingAtItsBranch()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var passed = Ref(t);
        var then = HandBuiltModel.Block(Run(f.Call(f.Take, passed)));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), t), then)));

        Assert.Equal<(object, LifetimeRelease)?>((u, LifetimeRelease.None), plan.ReleaseAt(then));
        Assert.Equal([new LifetimeMark(u, Owned: false)], plan.MarksAfter(passed));
    }

    [Fact]
    public void AMovingPatternInAConjunctionStillGuardsTheBranch()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Both(f.Condition(), f.Moving(Ref(u), t)), then)));

        Assert.Equal<(object, LifetimeRelease)?>((u, LifetimeRelease.AtExit), plan.ReleaseAt(then));
    }

    /// <summary>
    /// A branch a disjunction enters may run without the pattern having matched, so it is not the
    /// payload's scope; the union keeps its value and releases it at its own end.
    /// </summary>
    [Fact]
    public void AMovingPatternInADisjunctionOwnsNoBranch()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Either(f.Condition(), f.Moving(Ref(u), t)), then));

        Assert.Null(LocalLifetimes.Plan(body).ReleaseAt(then));
        Assert.Equal(LifetimeRelease.AtExit, Release(body, u));
    }

    [Fact]
    public void ALendingPatternElidesNothing()
    {
        var u = f.Local("u", f.TokenOrText);
        var t = f.Local("t");
        var then = HandBuiltModel.Block();
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Lending(Ref(u), t), then));

        Assert.Null(LocalLifetimes.Plan(body).ReleaseAt(then));
        Assert.Equal(LifetimeRelease.AtExit, Release(body, u));
    }

    [Fact]
    public void ATemporaryScrutineeIsOwnedByThePatternVariableForItsBranch()
    {
        var t = f.Local("t");
        var kept = f.Local("kept");
        var make = f.Making("Open", f.TokenOrText);
        var passed = Ref(kept);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(
            When(f.Lending(f.Call(make), t), HandBuiltModel.Block()),
            When(f.Moving(f.Call(make), kept), HandBuiltModel.Block(Run(f.Call(f.Take, passed))))));

        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(t));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(kept));
        Assert.Equal([new LifetimeMark(kept, Owned: false)], plan.MarksAfter(passed));
    }

    [Fact]
    public void AnAssignmentOverAValueTheHolderStillOwnsEndsIt()
    {
        var u = f.Local("u", f.TokenOrText);
        var assignment = Assign(u, f.New(2));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), Run(assignment)));

        Assert.Equal<(object, LifetimeRelease)?>((u, LifetimeRelease.AtExit), plan.Replaced(assignment));
    }

    [Fact]
    public void AnAssignmentOverAValueThatMayHaveMovedEndsItUnderTheFlag()
    {
        var u = f.Local("u", f.TokenOrText);
        var take = f.Taking("TakeUnion", f.TokenOrText);
        var assignment = Assign(u, f.New(2));
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), f.If(HandBuiltModel.Block(Run(f.Call(take, Ref(u))))), Run(assignment));

        Assert.Equal<(object, LifetimeRelease)?>((u, LifetimeRelease.Guarded), LocalLifetimes.Plan(body).Replaced(assignment));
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
    public void AnAssignmentThatMayStoreTheHoldersOwnValueEndsNothing(string selection)
    {
        var t = f.Local("t");
        var assignment = Assign(t, f.Selected(selection, Ref(t), f.New(2)));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Run(assignment)));

        Assert.Null(plan.Replaced(assignment));
    }

    [Fact]
    public void AnAssignmentInsideAnExpressionEndsNothing()
    {
        var t = f.Local("t");
        var r = f.Local("r");
        var inner = Assign(t, f.New(2));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Declare(r, inner)));

        Assert.Null(plan.Replaced(inner));
    }

    private static LifetimeRelease Release(Block body, LocalVariable local)
    {
        return LocalLifetimes.Plan(body).ReleaseOf(BodyWalker.DescendantsAndSelf(body)
            .OfType<LocalDeclarationStatement>()
            .Single(declaration => ReferenceEquals(declaration.Local, local)));
    }
}
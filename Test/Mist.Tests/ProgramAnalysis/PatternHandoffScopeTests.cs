using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternHandoffScopeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void TheInitializerBindingEndsInItsDeclaration()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var test = Moving(Ref(source));
        var declaration = Declare(f.Local("matched", f.Boolean), test);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(source, f.New(1)), declaration));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(declaration)));
        Assert.Same(handoff, plan.Taken(test));
        Assert.Same(source, handoff.Holder);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(handoff.Site.Binding));
    }

    [Theory]
    [InlineData("coalesce")]
    [InlineData("switch")]
    public void ASelectionOfFreshValuesHoldsTheResultUntilALaterMatch(string selection)
    {
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = selection == "coalesce"
            ? new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.New(2), f.Token)
            : f.Selected(selection, f.New(1), f.New(2));
        var test = Moving(scrutinee);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(branch));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(branch)));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.True(handoff.Temporary);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(handoff.Site.Binding));
    }

    [Theory]
    [InlineData("call", false)]
    [InlineData("switch", false)]
    [InlineData("coalesce", false)]
    [InlineData("ordinary-selection", false)]
    [InlineData("call", true)]
    [InlineData("switch", true)]
    [InlineData("coalesce", true)]
    public void AResumingSwitchHandsTheSameTemporaryToEachBinding(string selection, bool catchAll)
    {
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = selection switch
        {
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.New(2), f.Token),
            "switch" => f.Selected(selection, f.New(1), f.New(2)),
            "ordinary-selection" => f.Selected("switch", f.Call(new Method("MakeUnion", new UnionType([f.Token, f.Int32]), [], new MemberModifiers { IsStatic = true, IsOwned = true })), HandBuiltModel.Literal(f.Int32, 0)),
            _ => f.Call(f.Make),
        };
        var first = f.Local("first");
        var second = f.Local("second");
        var last = f.Local("last", f.Token, OwnershipKind.Owned);
        Pattern firstPattern = catchAll ? new CatchAllPattern(HandBuiltModel.Node(), f.Token, first) : new TypeTestPattern(HandBuiltModel.Node(), f.Token, first);
        var firstArm = new SwitchArm(HandBuiltModel.Node(), firstPattern, f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var secondArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, second), f.Condition(), HandBuiltModel.Literal(f.Int32, 2));
        var lastArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, last) { MovesScrutinee = true }, null, HandBuiltModel.Literal(f.Int32, 3));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, [firstArm, secondArm, lastArm], f.Int32);

        var body = HandBuiltModel.Block(Return(choice));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);
        var scope = BodyWalker.ScopeNodes(body).ToHashSet(ReferenceEqualityComparer.Instance);

        Assert.True(plan.HoldsScrutinee(choice));
        var release = plan.MatchedReleases([choice], [], scope);
        Assert.Same(scrutinee, Assert.Single(release.ByHolder).Key);
        Assert.Equal([first, second, last], release.Alternatives.Select(path => path.Holder).OfType<LocalVariable>());
        foreach(var arm in choice.Arms)
        {
            var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(arm)));
            Assert.Same(scrutinee, handoff.Holder);
            Assert.True(handoff.Temporary);
            Assert.Equal(arm.Guard is not null, handoff.Site.ResumesOnFailure);
            Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(handoff.Site.Binding));
        }
    }

    [Fact]
    public void NestedSwitchReleasesFollowHandoffsAcrossRepeatedHolders()
    {
        var result = HandBuiltModel.Literal(f.Int32, 1);
        var inner = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Make), [arm("inner", result)], f.Int32);
        var outer = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Make), [arm("first", inner, f.Condition()), arm("last", result)], f.Int32);
        var body = HandBuiltModel.Block(Return(outer));

        var exits = LocalLifetimes.ReleaseEffects(new FlowGraphs(), body, member: null);

        Assert.Equal(["first", "matched temporary", "inner", "matched temporary", "last", "matched temporary"], exits.Select(exit => exit.Name));

        SwitchArm arm(string name, Expression value, Expression? guard = null)
        {
            return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, f.Local(name)), guard, value);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void AGuardFailureReturnsTheTemporaryOnlyIfALaterArmTestsIt(int bindingCount, bool laterTypeTest)
    {
        var scrutinee = f.Call(f.Make);
        var result = HandBuiltModel.Literal(f.Int32, 0);
        var bindings = Enumerable.Range(0, bindingCount).Select(i => new SwitchArm(HandBuiltModel.Node(),
            new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local($"binding{i}")), f.Condition(), result)).ToArray();
        var arms = bindings.ToList();
        if(laterTypeTest)
        {
            arms.Add(new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), f.Condition(), result));
        }

        var discard = new CatchAllPattern(HandBuiltModel.Node(), f.Token, null);
        arms.Add(new SwitchArm(HandBuiltModel.Node(), discard, f.Condition(), result));
        arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, result));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        Assert.True(plan.HoldsScrutinee(choice));
        for(var i = 0; i < bindings.Length; i++)
        {
            var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(bindings[i])));
            Assert.Same(scrutinee, handoff.Holder);
            Assert.Equal(i < bindings.Length - 1 || laterTypeTest, handoff.Site.ResumesOnFailure);
            Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(handoff.Site.Binding));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInfallibleTypedGuardReceivesASelectedTemporaryRegardlessOfALaterGuard(bool laterGuard)
    {
        var union = new UnionType([f.Token, f.Int32]);
        var make = new Method("MakeUnion", union, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = f.Selected("switch", f.Call(make), f.Call(make));
        var binding = f.Local("matched");
        var result = HandBuiltModel.Literal(f.Int32, 0);
        var matched = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding),
            HandBuiltModel.Literal(f.Boolean, true), result);
        var arms = new List<SwitchArm> { matched };
        if(laterGuard)
        {
            arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), union, f.Local("later", union)), f.Condition(), result));
        }

        arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), union, null), null, result));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        Assert.True(plan.HoldsScrutinee(choice));
        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(matched)));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.True(handoff.Temporary);
        Assert.False(handoff.Site.ResumesOnFailure);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData("fresh")]
    [InlineData("local")]
    [InlineData("coalesce")]
    public void DiscardArmsHoldASelectedTemporaryThroughTheResult(string source)
    {
        var local = f.Local("source", f.Token, OwnershipKind.Owned);
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = source switch
        {
            "local" => f.Selected("switch", Ref(local), Ref(local)),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.New(2), f.Token),
            _ => f.Selected("switch", f.New(1), f.New(2)),
        };
        var result = HandBuiltModel.Literal(f.Int32, 0);
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), f.Condition(), result),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, result),
        ], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(local, f.New(3)), Return(choice)));

        Assert.Equal(source != "local", plan.HoldsScrutinee(choice));
        Assert.Empty(plan.Handoffs);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(local));
    }

    [Fact]
    public void ADiscardArmKeepsAnOwningBindingYieldedByTheInnerSwitch()
    {
        var binding = f.Local("inner");
        var inner = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Make),
        [
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding), null, Ref(binding)),
        ], f.Token);
        var outer = new SwitchExpression(HandBuiltModel.Node(), inner,
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, HandBuiltModel.Literal(f.Int32, 0)),
        ], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(outer)));

        Assert.True(plan.HoldsScrutinee(outer));
        Assert.Null(plan.Taken(outer.Arms[0]));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData("catch-all", false, 0)]
    [InlineData("catch-all", true, 0)]
    [InlineData("catch-all", true, 2)]
    [InlineData("catch-all-after-move", false, 0)]
    [InlineData("conjunction", false, 0)]
    [InlineData("conjunction", true, 0)]
    [InlineData("conjunction", true, 2)]
    [InlineData("typed-after-move", false, 0)]
    [InlineData("typed-after-move", true, 0)]
    [InlineData("typed-after-move", true, 2)]
    public void ADiscardArmKeepsTheTemporaryYieldedByAWholeValueBinding(string pattern, bool alwaysTrueGuard, int laterGuards)
    {
        var earlierMovingArm = pattern is "catch-all-after-move" or "typed-after-move";
        var make = earlierMovingArm
            ? new Method("MakeUnion", new UnionType([f.Token, f.Holder]), [], new MemberModifiers { IsStatic = true, IsOwned = true })
            : f.Make;
        var source = f.Call(make);
        var binding = f.Local("inner", pattern == "typed-after-move" ? f.Token : source.Type);
        var guard = alwaysTrueGuard ? HandBuiltModel.Literal(f.Boolean, true) : null;
        var catchAll = new CatchAllPattern(HandBuiltModel.Node(), binding.Type, binding);
        Pattern matchedPattern = pattern switch
        {
            "conjunction" => new ConjunctionPattern(HandBuiltModel.Node(), f.Token, [new TypeTestPattern(HandBuiltModel.Node(), f.Token, null), catchAll]),
            "typed-after-move" => new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding),
            _ => catchAll,
        };
        var matched = new SwitchArm(HandBuiltModel.Node(), matchedPattern, guard, Ref(binding));
        var arms = new List<SwitchArm>();
        if(earlierMovingArm)
        {
            f.Holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = f.Holder });
            var moved = f.Local("moved", f.Holder, OwnershipKind.Owned);
            var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Holder, moved) { MovesScrutinee = true };
            arms.Add(new SwitchArm(HandBuiltModel.Node(), moving, null, f.Call(make)));
        }

        arms.Add(matched);
        for(var index = 0; index < laterGuards; index++)
        {
            var later = f.Local($"later{index}", source.Type);
            arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, later), f.Condition(), Ref(later)));
        }

        arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, null), null, f.Call(make)));
        var inner = new SwitchExpression(HandBuiltModel.Node(), source, arms, source.Type);
        var discard = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), source.Type, null), null, HandBuiltModel.Literal(f.Int32, 0));
        var outer = new SwitchExpression(HandBuiltModel.Node(), inner, [discard], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(outer)));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(matched)));
        Assert.Same(source, handoff.Holder);
        Assert.True(handoff.Temporary);
        Assert.True(plan.HoldsScrutinee(outer));
        Assert.Null(plan.Taken(discard));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData("call", false)]
    [InlineData("call", true)]
    [InlineData("switch", false)]
    public void AGuardedCatchAllOwnsTheTemporaryBeforeTheDiscard(string selection, bool guardedDiscard)
    {
        var scrutinee = selection == "switch" ? f.Selected(selection, f.New(1), f.New(2)) : f.Call(f.Make);
        var binding = f.Local("binding");
        var result = HandBuiltModel.Literal(f.Int32, 0);
        var first = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, binding), f.Condition(), result);
        var discard = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), null, result);
        var arms = new List<SwitchArm> { first };
        if(guardedDiscard)
        {
            arms.Add(new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, null), f.Condition(), result));
        }

        arms.Add(discard);
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(first)));
        Assert.Same(handoff, plan.Taken(first));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.True(handoff.Temporary);
        Assert.False(handoff.Site.ResumesOnFailure);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(binding));
    }

    [Fact]
    public void TheLastGuardedBindingTakesTheTemporaryWhenAnEarlierMovingPatternDoesNotMatch()
    {
        var union = new UnionType([f.Token, f.Holder]);
        var make = new Method("MakeUnion", union, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = f.Call(make);
        var moving = new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("first", ownership: OwnershipKind.Owned)) { MovesScrutinee = true };
        var binding = f.Local("last", union);
        var result = HandBuiltModel.Literal(f.Int32, 0);
        var last = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), union, binding), f.Condition(), result);
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), moving, null, result),
            last,
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), union, null), null, result),
        ], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(last)));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.False(handoff.Site.ResumesOnFailure);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedUnionKeepsItsReleaseObligationAcrossAnUntrackedOwnedGuard(bool discard)
    {
        var other = f.Box;
        other.Modifiers = new MemberModifiers { IsOwned = true };
        var union = new UnionType([f.Token, other]);
        var make = new Method("MakeUnion", union, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = f.Selected("switch", f.Call(make), f.Call(make));
        var first = f.Local("first", other);
        var second = f.Local("second", other);
        var last = f.Local("last");
        var firstArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), other, first), f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var secondArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), other, second), null, HandBuiltModel.Literal(f.Int32, 2));
        Pattern lastPattern = discard ? new CatchAllPattern(HandBuiltModel.Node(), union, null) : new TypeTestPattern(HandBuiltModel.Node(), f.Token, last);
        var lastArm = new SwitchArm(HandBuiltModel.Node(), lastPattern, null, HandBuiltModel.Literal(f.Int32, 3));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, [firstArm, secondArm, lastArm], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        Assert.True(plan.HoldsScrutinee(choice));
        Assert.Null(plan.Taken(firstArm));
        Assert.Null(plan.Taken(secondArm));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(first));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(second));
        if(discard)
        {
            Assert.Null(plan.Taken(lastArm));
        }
        else
        {
            var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(lastArm)));
            Assert.Same(scrutinee, handoff.Holder);
            Assert.True(handoff.Temporary);
            Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(last));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectedOwnedUnionTransfersTheTrackedBindingEvenWithAnUntrackedAlternative(bool discard)
    {
        var other = f.Box;
        other.Modifiers = new MemberModifiers { IsOwned = true };
        var union = new UnionType([f.Token, other]);
        var make = new Method("MakeUnion", union, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var otherHeld = f.Local("otherHeld", other);
        var tokenHeld = f.Local("tokenHeld");
        var inner = new SwitchExpression(HandBuiltModel.Node(), f.Call(make),
        [
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), other, otherHeld), null, Ref(otherHeld)),
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, tokenHeld), null, Ref(tokenHeld)),
        ], union);
        var last = f.Local("last");
        Pattern lastPattern = discard ? new CatchAllPattern(HandBuiltModel.Node(), union, null) : new TypeTestPattern(HandBuiltModel.Node(), f.Token, last);
        var choice = new SwitchExpression(HandBuiltModel.Node(), inner,
        [
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), other, f.Local("first", other)), f.Condition(), HandBuiltModel.Literal(f.Int32, 1)),
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), other, f.Local("second", other)), null, HandBuiltModel.Literal(f.Int32, 2)),
            new SwitchArm(HandBuiltModel.Node(), lastPattern, null, HandBuiltModel.Literal(f.Int32, 3)),
        ], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        Assert.True(plan.HoldsScrutinee(choice));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(otherHeld));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(tokenHeld));
        Assert.Equal(discard ? LifetimeRelease.None : LifetimeRelease.Guarded, plan.ReleaseOf(last));
    }

    [Fact]
    public void ASwitchResultThatNamesItsOwnBindingTransfersTheValueToTheOuterSwitch()
    {
        var held = f.Local("held");
        var innerArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, held), null, Ref(held));
        var inner = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Make), [innerArm], f.Token);
        var first = f.Local("first");
        var last = f.Local("last");
        var firstArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, first), f.Condition(), HandBuiltModel.Literal(f.Int32, 1));
        var lastArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, last), null, HandBuiltModel.Literal(f.Int32, 2));
        var choice = new SwitchExpression(HandBuiltModel.Node(), inner, [firstArm, lastArm], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        Assert.True(plan.HoldsScrutinee(choice));
        Assert.Same(inner, Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(firstArm))).Holder);
        Assert.Same(inner, Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(lastArm))).Holder);
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(held));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(first));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(last));
    }

    [Theory]
    [InlineData("literal")]
    [InlineData("compound")]
    [InlineData("catch-all")]
    public void AnInfallibleGuardDoesNotResumeTheTemporaryInAMixedSwitch(string shape)
    {
        var scrutinee = f.Call(f.Make);
        var first = f.Local("first");
        var last = f.Local("last", f.Token, OwnershipKind.Owned);
        var always = HandBuiltModel.Literal(f.Boolean, true);
        Expression guard = shape switch
        {
            "compound" => new BinaryExpression(HandBuiltModel.Node(), f.Condition(), BinaryOperatorKind.LogicalOr, always, f.Boolean),
            "catch-all" => new IsPatternExpression(HandBuiltModel.Node(), f.Condition(), new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, null), f.Boolean),
            _ => always,
        };
        var firstArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, first), guard, HandBuiltModel.Literal(f.Int32, 1));
        var lastArm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), f.Token, last) { MovesScrutinee = true }, null, HandBuiltModel.Literal(f.Int32, 2));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, [firstArm, lastArm], f.Int32);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Return(choice)));

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(plan.Bound(firstArm)));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.True(handoff.Temporary);
        Assert.False(handoff.Site.ResumesOnFailure);
        Assert.False(Assert.Single(plan.Bound(lastArm)).Site.ResumesOnFailure);
    }

    private IsPatternExpression Moving(Expression scrutinee)
    {
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Boolean);
    }
}
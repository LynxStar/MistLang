using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;
using static Mist.Tests.Helpers.StoreFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableSelectionRowsTests
{
    private readonly StoreFragments f = new();
    private readonly UsesFragments u;
    private readonly LocalVariable a;
    private readonly LocalVariable b;
    private readonly LocalVariable g;
    private readonly LocalVariable k;

    public UsesTableSelectionRowsTests()
    {
        u = f.U;
        a = u.Local("a", u.F.Engine);
        b = u.Local("b", u.F.Engine);
        g = u.Local("g", u.Gauge);
        k = u.Local("k", u.F.Int32);
    }

    [Fact]
    public void ACoalesceStandsForEachPlaceItMayYieldAndReadsItsLeftOperandForTheTest()
    {
        var named = Coalesce(UsesFragments.Ref(a), UsesFragments.Ref(b));
        var mixed = Coalesce(UsesFragments.Ref(a), UsesFragments.New(u.F.Engine, null, []));
        var fresh = Coalesce(UsesFragments.New(u.F.Engine, null, []), UsesFragments.New(u.F.Engine, null, []));
        var copies = Coalesce(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V), f.One());

        Assert.Equal("Places a b", f.Stood(named));
        Assert.Equal([["a:Read"]], f.Told(named));
        Assert.Equal("Places a tmp", f.Stood(mixed));
        Assert.Equal("Temporary tmp tmp", f.Stood(fresh));
        Assert.Equal("Copy", f.Stood(copies));
        Assert.Empty(f.At(copies));
    }

    [Fact]
    public void ACloneOverOneOfSeveralPlacesUsesEachOfThemAtTheClonesLevelAndTheWalkRefusesWhatALeaseCannotGrant()
    {
        var x = u.Local("x", u.F.Engine, Holder.Frozen);
        var y = u.Local("y", u.F.Engine, Holder.Frozen);
        _ = f.Signed(CloneFragments.Clone(u.F.Engine), NestedFragments.Level(ThisTier.Borrowed));
        var clone = new CloneExpression(HandBuiltModel.Node(), Coalesce(UsesFragments.Ref(x), UsesFragments.Ref(y)));
        var sunk = UsesFragments.Call(f.S.Sink(), null, clone);

        var copying = Assert.Single(UsesTable.Operand(clone, f.View(sunk)).First);
        var refused = f.Walk(sunk).Uses;

        Assert.Equal(["x:Borrow", "y:Borrow"], UsesFragments.Uses(copying));
        Assert.All(copying.Uses, use => Assert.Equal(UseRole.Receiver, use.Role));
        Assert.Equal([new Place(x), new Place(y)], refused.Select(refusal => refusal.Use.Place));
        Assert.All(refused, refusal => Assert.Equal(Holder.Frozen, refusal.Holder));
    }

    [Fact]
    public void ASwitchStandsForEachPlaceItsArmsMayYieldAndAPlaceTwoArmsYieldIsOneUse()
    {
        var switched = Switch(
            UsesFragments.Ref(k), u.F.Engine, Arm(Test(u.F.Int32), UsesFragments.Ref(a)), Arm(Test(u.F.Int32), UsesFragments.Ref(b)), Arm(Any(u.F.Int32), UsesFragments.Ref(a)));
        var sunk = UsesFragments.Call(f.S.Sink(), null, switched);

        Assert.Equal("Places a b", f.Stood(switched));
        Assert.Empty(f.At(switched));
        Assert.Equal([["a:Move", "b:Move"]], f.Told(sunk));
    }

    [Fact]
    public void AnArmsRunReadsTheScrutineeForItsTestUnlessItsPatternIsADiscard()
    {
        var lease = u.Local("l", u.Gauge, Holder.Frozen);
        var tested = Arm(Test(u.Gauge), f.One());
        var discard = Arm(Any(u.Gauge), f.One());
        var switched = Switch(UsesFragments.Ref(g), u.F.Int32, tested, discard);
        var copied = Arm(Test(u.F.Int32), f.One());
        var first = Arm(Test(u.Gauge), f.One());
        var second = Arm(Test(u.Gauge), f.One());
        var cloned = Switch(new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)), u.F.Int32, first, second);

        Assert.Equal([["g:Read"]], f.Told(tested, switched, FlowStepKind.Run));
        Assert.Empty(f.At(discard, switched, FlowStepKind.Run));
        Assert.Empty(f.At(copied, Switch(UsesFragments.Ref(k), u.F.Int32, copied), FlowStepKind.Run));
        Assert.Equal([["l:LiveView", "+tmp"], ["tmp:Read"]], f.Told(first, cloned, FlowStepKind.Run));
        Assert.Equal([["tmp:Read"]], f.Told(second, cloned, FlowStepKind.Run));
    }

    [Fact]
    public void AnArmsResultReachedThroughANameItsPatternLentStandsForTheSamePlaceUnderTheScrutinee()
    {
        var n = u.Local("n", u.Gauge, Holder.Borrowed);
        var whole = Arm(Test(u.Gauge, n), UsesFragments.Ref(n));
        var inner = Arm(Test(u.Gauge, n), OwnedSlotFragments.Access(UsesFragments.Ref(n), u.Inner));
        var switched = Switch(UsesFragments.Ref(g), u.Gauge, whole);
        var reached = Switch(UsesFragments.Ref(g), u.F.Engine, inner);

        Assert.Equal("Places g", f.Stood(whole, switched));
        Assert.Equal("Places g", f.Stood(switched));
        Assert.Equal("Places g.Inner", f.Stood(inner, reached));
        Assert.Equal("Places g.Inner", f.Stood(reached));
        Assert.Equal([["~n"]], f.Told(whole, switched, FlowStepKind.End));
    }

    [Fact]
    public void AnArmHandsOnANameThatOwnsTheValueItsResultIsReachedThrough()
    {
        var m = u.Local("m", u.Gauge);
        var whole = Arm(Test(u.Gauge, m, moves: true), UsesFragments.Ref(m));
        var inner = Arm(Test(u.Gauge, m, moves: true), OwnedSlotFragments.Access(UsesFragments.Ref(m), u.Inner));
        var apart = Arm(Test(u.Gauge, m, moves: true), f.One());
        var switched = Switch(UsesFragments.Ref(g), u.Gauge, whole);
        var reached = Switch(UsesFragments.Ref(g), u.F.Engine, inner);
        var counted = Switch(UsesFragments.Ref(g), u.F.Int32, apart);

        Assert.Equal("Temporary m", f.Stood(whole, switched));
        Assert.Equal("Temporary m", f.Stood(switched));
        Assert.Equal("Temporary m", f.Stood(inner, reached));
        Assert.Equal("Places m.Inner", f.Stood(reached));
        Assert.Empty(f.At(whole, switched, FlowStepKind.End));
        Assert.Empty(f.At(inner, reached, FlowStepKind.End));
        Assert.Equal([["~m", "m:End"]], f.Told(apart, counted, FlowStepKind.End));
    }

    [Fact]
    public void TheFullExpressionEndsTheNameAnArmHandedOnAndALeaseOfItsFieldThatOutlivesItIsRefusedThere()
    {
        var m = u.Local("m", u.Gauge);
        SwitchExpression inner()
        {
            return Switch(UsesFragments.Ref(g), u.F.Engine, Arm(Test(u.Gauge, m, moves: true), OwnedSlotFragments.Access(UsesFragments.Ref(m), u.Inner)));
        }

        var whole = Switch(UsesFragments.Ref(g), u.Gauge, Arm(Test(u.Gauge, m, moves: true), UsesFragments.Ref(m)));
        var made = StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, []));
        var sunk = f.Walk(HandBuiltModel.Block(made, StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink("owned", u.Gauge), null, whole))));
        var looked = f.Walk(HandBuiltModel.Block(made, StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink("frozen"), null, inner()))));
        var moved = f.Walk(HandBuiltModel.Block(made, StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink(), null, inner()))));
        var kept = f.Walk(HandBuiltModel.Block(made, StatementUsesFragments.Declare(u.Local("z", u.F.Engine, Holder.Frozen), inner())));

        var taken = Assert.Single(moved.Uses);
        var outlived = Assert.Single(kept.Uses);

        Assert.True(sunk.IsClean);
        Assert.True(looked.IsClean);
        Assert.Equal((new Place(m).Field(u.Inner), UseAction.Move, Holder.Owner), (taken.Use.Place, taken.Use.Action, taken.Holder));
        Assert.Equal((new Place(m), UseAction.End, Holder.Frozen), (outlived.Use.Place, outlived.Use.Action, outlived.Lent?.Tier));
    }

    [Fact]
    public void AnArmThatIsPassedOverEndsTheGrantOfTheNameItsPatternLent()
    {
        var n = u.Local("n", u.Gauge, Holder.Borrowed);
        var check = UsesFragments.Call(u.Static("Check", u.F.Int32), null);
        var touch = UsesFragments.Call(f.S.Sink("borrowed", u.Gauge), null, UsesFragments.Ref(g));
        var switched = Switch(UsesFragments.Ref(g), u.F.Int32, Arm(Test(u.Gauge, n), f.One(), check), Arm(Any(u.Gauge), touch));
        var held = Switch(UsesFragments.Ref(g), u.F.Int32, Arm(Test(u.Gauge, n), UsesFragments.Call(f.S.Sink("borrowed", u.Gauge), null, UsesFragments.Ref(g))));
        var made = StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, []));

        var lent = Assert.Single(f.Walk(HandBuiltModel.Block(made, StatementUsesFragments.Run(held))).Uses);

        Assert.True(f.Walk(HandBuiltModel.Block(made, StatementUsesFragments.Run(switched))).IsClean);
        Assert.Equal((UseAction.Borrow, Holder.Borrowed), (lent.Use.Action, lent.Lent?.Tier));
    }

    [Fact]
    public void AValueMovedInOneArmIsMovedForWhatReadsItAfterTheSwitch()
    {
        var look = UsesFragments.Call(f.S.Sink("frozen"), null, UsesFragments.Ref(a));
        var switched = Switch(
            UsesFragments.Ref(k), u.F.Int32, Arm(Test(u.F.Int32), UsesFragments.Call(f.S.Sink(), null, UsesFragments.Ref(a))), Arm(Any(u.F.Int32), f.One()));

        var refused = Assert.Single(f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Run(switched),
            StatementUsesFragments.Run(look))).Uses);

        Assert.Same(look.Arguments[0], refused.Use.At);
        Assert.Equal(new Place(a), refused.Moved);
    }

    [Fact]
    public void AWithOverAnOwnerOrALeaseHoldsAGrantFromEachAndTakesNeither()
    {
        var n = new NestedFragments();
        var h = n.U.Local("h", n.Conn);
        var l = n.U.Local("l", n.Conn, Holder.Frozen);
        var c = n.U.Local("c", n.Conn, Holder.Frozen);
        var scope = NestedFragments.With(Coalesce(UsesFragments.Ref(h), UsesFragments.Ref(l)), c);

        var installed = Assert.Single(n.At(scope, kind: FlowStepKind.Run));

        Assert.Equal(["h:Freeze", "l:Freeze"], UsesFragments.Uses(installed));
        Assert.All(installed.Uses, use => Assert.Same(c, use.Until));
        Assert.False(UsesTable.TakesValue(scope, n.View(scope)));
    }
}
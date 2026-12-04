using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    public void ACoalesceRunsItsLeftOperandsCloneAtItsOwnTestAndLeavesItsRightOperandsToItsTaker()
    {
        var lease = u.Local("l", u.F.Engine, Holder.Borrowed);
        var left = Coalesce(new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)), UsesFragments.Ref(b));
        var right = Coalesce(UsesFragments.Ref(a), new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)));
        var early = UsesFragments.Call(f.S.Sink(), null, left);
        var late = UsesFragments.Call(f.S.Sink(), null, right);

        Assert.Equal([["l:LiveView", "+tmp"], ["tmp:Read"]], f.Told(left, early));
        Assert.Equal([["tmp:Move", "b:Move"]], f.Told(early));
        Assert.Equal([["a:Read"]], f.Told(right, late));
        Assert.Equal([["l:LiveView", "+tmp"], ["a:Move", "tmp:Move"]], f.Told(late));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APatternBindingKeepsAnAssignmentResultReadOnly(bool typePattern)
    {
        var held = u.Local("held", u.F.Engine, Holder.Frozen);
        var stored = Assign(UsesFragments.Ref(a), UsesFragments.New(u.F.Engine, null, []));
        var arm = Arm(typePattern ? Test(u.F.Engine, held) : Any(u.F.Engine, held), UsesFragments.Ref(held));
        var selected = Switch(stored, u.F.Engine, arm);
        var sunk = UsesFragments.Call(f.S.Sink(), null, selected);

        var refusal = Assert.Single(f.Walk(sunk).Uses);

        Assert.Same(selected, refusal.Use.At);
        Assert.Equal((new Place(a), UseAction.Move, Holder.Frozen), (Assert.IsType<SlotRead>(refusal.Use.Place.Root).Source, refusal.Use.Action, refusal.Holder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APatternBindingKeepsThePositionsOfATupleAssignmentResult(bool project)
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Engine);
        var held = u.Local("held", pair, Holder.Frozen);
        var targets = OwnedSlotFragments.Literal(pair, UsesFragments.Ref(a), UsesFragments.Ref(b));
        var values = OwnedSlotFragments.Literal(pair, UsesFragments.New(u.F.Engine, null, []), UsesFragments.New(u.F.Engine, null, []));
        var stored = Assign(targets, values);
        var result = project ? OwnedSlotFragments.Access(UsesFragments.Ref(held), pair.PositionalFields[0]) : (Expression)UsesFragments.Ref(held);
        var selected = Switch(stored, result.Type, Arm(Any(pair, held), result));
        var sunk = UsesFragments.Call(f.S.Sink("owned", result.Type), null, selected);
        var read = UsesFragments.Call(f.S.Sink("frozen", result.Type), null, selected);

        var expected = project ? new[] { new Place(a) } : [new Place(a), new Place(b)];
        var refused = f.Walk(sunk).Uses;

        Assert.Equal(expected, refused.Select(refusal => Assert.IsType<SlotRead>(refusal.Use.Place.Root).Source));
        Assert.All(refused, refusal => Assert.Same(selected, refusal.Use.At));
        Assert.True(f.Walk(read).IsClean);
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
        var only = Arm(Any(u.Gauge), f.One());
        var untested = Switch(new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)), u.F.Int32, only);

        Assert.Equal([["l:LiveView", "+tmp"]], f.Told(only, untested, FlowStepKind.Run));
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
    public void AnArmsResultReachedThroughANameItsGuardLentStandsUnderWhatTheGuardTested()
    {
        var n = u.Local("n", u.Gauge, Holder.Borrowed);
        var guarded = Arm(Any(u.Gauge), UsesFragments.Ref(n), f.Is(UsesFragments.Ref(g), Test(u.Gauge, n)));
        var switched = Switch(UsesFragments.Ref(g), u.Gauge, guarded);

        Assert.Equal("Places g", f.Stood(guarded, switched));
        Assert.Equal("Places g", f.Stood(switched));
        Assert.Equal([["~n"]], f.Told(guarded, switched, FlowStepKind.End));
    }

    [Fact]
    public void AnArmsResultReachedThroughAChainOfItsOwnLentNamesStandsUnderTheScrutinee()
    {
        var n = u.Local("n", u.Gauge, Holder.Borrowed);
        var d = u.Local("d", u.Gauge, Holder.Borrowed);
        var e = u.Local("e", u.F.Engine, Holder.Borrowed);
        var m = u.Local("m", u.Gauge);
        var narrowed = Arm(Test(u.Gauge, n), UsesFragments.Ref(d), f.Is(UsesFragments.Ref(n), Test(u.Gauge, d)));
        var inner = Arm(Test(u.Gauge, n), UsesFragments.Ref(e), f.Is(OwnedSlotFragments.Access(UsesFragments.Ref(n), u.Inner), Test(u.F.Engine, e)));
        var owning = Arm(Test(u.Gauge, m, moves: true), UsesFragments.Ref(d), f.Is(UsesFragments.Ref(m), Test(u.Gauge, d)));
        var switched = Switch(UsesFragments.Ref(g), u.Gauge, narrowed);
        var reached = Switch(UsesFragments.Ref(g), u.F.Engine, inner);
        var handed = Switch(UsesFragments.Ref(g), u.Gauge, owning);

        Assert.Equal("Places g", f.Stood(narrowed, switched));
        Assert.Equal("Places g", f.Stood(switched));
        Assert.Equal([["~d"], ["~n"]], f.Told(narrowed, switched, FlowStepKind.End));
        Assert.Equal("Places g.Inner", f.Stood(inner, reached));
        Assert.Equal("Places g.Inner", f.Stood(reached));
        Assert.Equal("Temporary m", f.Stood(owning, handed));
        Assert.Equal("Temporary m", f.Stood(handed));
        Assert.Equal([["~d"]], f.Told(owning, handed, FlowStepKind.End));
    }

    [Fact]
    public void ALeaseOfAResultNarrowedInAnArmsGuardLendsTheScrutineeForTheLeasesLength()
    {
        var n = u.Local("n", u.Gauge, Holder.Borrowed);
        var d = u.Local("d", u.Gauge, Holder.Borrowed);
        var other = u.Local("other", u.Gauge);
        var switched = Switch(
            UsesFragments.Ref(g),
            u.Gauge,
            Arm(Test(u.Gauge, n), UsesFragments.Ref(d), f.Is(UsesFragments.Ref(n), Test(u.Gauge, d))),
            Arm(Any(u.Gauge), UsesFragments.Ref(other)));
        var sunk = UsesFragments.Call(f.S.Sink("owned", u.Gauge), null, UsesFragments.Ref(g));

        var refused = Assert.Single(f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(g, UsesFragments.New(u.Gauge, null, [])),
            StatementUsesFragments.Declare(other, UsesFragments.New(u.Gauge, null, [])),
            StatementUsesFragments.Declare(u.Local("r", u.Gauge, Holder.Frozen), switched),
            StatementUsesFragments.Run(sunk))).Uses);

        Assert.Same(sunk.Arguments[0], refused.Use.At);
        Assert.Equal((new Place(g), UseAction.Move, Holder.Frozen), (refused.Use.Place, refused.Use.Action, refused.Lent?.Tier));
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
    public void TheEndOfANameAnArmHandedOnReadsWhatItsDropReadsFromContext()
    {
        var pool = OwnedSlotFragments.Class("Pool", new MemberModifiers { IsOwned = true });
        var held = OwnedSlotFragments.Hold(pool, "Held", u.F.Engine);
        pool.MethodsList.Add(f.Signed(new Method("Drop", u.F.Int32, [], default) { DeclaringType = pool }, NestedFragments.Reading(u.Gauge, Holder.Frozen)));
        var read = new Installed(u.Gauge, Holder.Frozen);
        var m = u.Local("m", pool);
        var reached = Switch(UsesFragments.Ref(u.Local("p", pool)), u.F.Engine, Arm(Test(pool, m, moves: true), OwnedSlotFragments.Access(UsesFragments.Ref(m), held)));
        var statement = StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink("frozen"), null, reached));
        f.Context.Add(read);

        var ended = f.At(statement, kind: FlowStepKind.End)[0].Uses;

        Assert.Equal([new Place(m), new Place(read)], ended.Select(use => use.Place));
        Assert.Equal([UseAction.End, UseAction.Freeze], ended.Select(use => use.Action));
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
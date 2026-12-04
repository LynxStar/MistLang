using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableNestedRowsTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;
    private readonly LocalVariable g;
    private readonly LocalVariable e;
    private readonly LocalVariable t;

    public UsesTableNestedRowsTests()
    {
        u = n.U;
        g = u.Local("g", u.Gauge);
        e = u.Local("e", u.F.Engine);
        t = u.Local("t", u.Pending);
    }

    [Fact]
    public void AnAsyncBlockIsGrantedEachLeaseItsBodyNeedsUntilTheLocalItsTaskIsBoundTo()
    {
        var block = n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true), new Need(e, Holder.Borrowed, AsLeaseArgument: true));

        var made = Assert.Single(n.At(block, HandBuiltModel.Block(LendFragments.Declare(t, block))));

        Assert.Equal(["g:Freeze", "e:Borrow"], UsesFragments.Uses(made));
        Assert.All(made.Uses, use => Assert.Equal((t, block), (use.Until, use.At)));
        Assert.Empty(made.Refused);
        Assert.Empty(made.Starts);
        Assert.Equal("Copy", u.Stood(block));
    }

    [Fact]
    public void AnAsyncBlocksGrantIsMadeOnThePlaceItsNeedNamesThereAndThroughThatPlacesHolder()
    {
        var l = u.Local("l", u.Gauge, Holder.Frozen);
        var x = u.Local("x", u.Gauge, Holder.Borrowed);
        var h = u.Local("h", n.Conn);
        var c = u.Local("c", n.Conn, Holder.Borrowed);
        var changing = n.Spawn(new Need(l, Holder.Borrowed, AsLeaseArgument: true), new Need(x, Holder.BorrowedRef, AsLeaseArgument: true));
        var inside = n.Spawn(new Need(h, Holder.Frozen, AsLeaseArgument: true));
        var scope = NestedFragments.With(UsesFragments.Ref(h), c, LendFragments.Declare(t, inside));

        var lent = Assert.Single(n.At(changing, HandBuiltModel.Block(LendFragments.Declare(t, changing)))).Uses;
        var named = Assert.Single(Assert.Single(n.At(inside, scope)).Uses);

        Assert.Equal(2, lent.Length);
        Assert.Equal((new Place(l), Holder.Frozen, UseAction.Borrow), (lent[0].Place, lent[0].Holder, lent[0].Action));
        Assert.Equal((new Place(x), Holder.Borrowed, UseAction.SlotBorrow), (lent[1].Place, lent[1].Holder, lent[1].Action));
        Assert.All(lent, use => Assert.False(OwnershipTable.HolderAllows(use.Holder, use.Action, fieldsFollowed: 0)));
        Assert.Equal((new Place(c), Holder.Borrowed, UseAction.Freeze, t), (named.Place, named.Holder, named.Action, named.Until));
    }

    [Fact]
    public void AnAsyncBlocksNeedOfThisIsAGrantOfThis()
    {
        var block = n.Spawn(new Need(BodyView.ThisRoot, Holder.ReadonlyRef, AsLeaseArgument: true));

        Assert.Equal(["this:LiveView"], UsesFragments.Uses(n.At(block, HandBuiltModel.Block(LendFragments.Declare(t, block)))));
    }

    [Fact]
    public void AnAsyncBlockThatNeedsAnEnclosingValueOtherwiseThanAsALeaseArgumentCapturesIt()
    {
        var used = n.Spawn(new Need(g, Holder.Borrowed, AsLeaseArgument: false));
        var moved = n.Spawn(new Need(e, Holder.Owner, AsLeaseArgument: true));

        var refused = Assert.Single(Assert.Single(n.At(used, HandBuiltModel.Block(LendFragments.Declare(t, used)))).Refused);

        Assert.Equal(new RowRefusal(RowReason.Captured, used, g), refused);
        Assert.Empty(UsesFragments.Uses(n.At(used, HandBuiltModel.Block(LendFragments.Declare(t, used)))));
        Assert.Equal([RowReason.Captured], UsesFragments.Refused(n.At(moved, HandBuiltModel.Block(LendFragments.Declare(t, moved)))));
    }

    [Fact]
    public void AnAsyncBlockAwaitedAtOnceHoldsItsGrantsForItsOwnStepAndADiscardedOneUntilItsBlockIsLeft()
    {
        var awaited = n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true));
        var discarded = n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true));
        var body = HandBuiltModel.Block(NestedFragments.Run(u.Await(awaited)), NestedFragments.Run(discarded));

        Assert.Null(Assert.Single(Assert.Single(n.At(awaited, body)).Uses).Until);
        Assert.Same(body, Assert.Single(Assert.Single(n.At(discarded, body)).Uses).Until);
    }

    [Fact]
    public void AnAsyncBlockThatHoldsAGrantIsTakenOnlyByAnAwaitADeclarationOrAStatement()
    {
        var holding = n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true));
        var idle = n.Spawn();
        var keep = n.Static("Keep", u.F.Int32, MemberSignature.Nothing, new Parameter("task", u.Pending));

        var passed = Assert.Single(n.At(holding, UsesFragments.Call(keep, null, holding)));

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.PendingTaskEscapes, holding, new Lending(new Place(g), null))], passed.Refused);
        Assert.Null(Assert.Single(passed.Uses).Until);
        Assert.Empty(UsesFragments.Refused(n.At(idle, UsesFragments.Call(keep, null, idle))));
    }

    [Fact]
    public void AnAsyncBlockIsGrantedWhatItsBodyReadsFromContextWhereItIsCreated()
    {
        var c = u.Local("c", n.Conn, Holder.Borrowed);
        var block = n.Signed(n.Spawn(), NestedFragments.Reading(n.Conn, Holder.Frozen));
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("h", n.Conn)), c, LendFragments.Declare(t, block));

        var read = Assert.Single(Assert.Single(n.At(block, scope)).Uses);

        Assert.Equal((new Place(c), UseAction.Freeze, t, UseRole.Installed), (read.Place, read.Action, read.Until, read.Role));
    }

    [Fact]
    public void ACallUnderTheAsyncFunctorMayLendAnEnclosingValueToItsTaskAndMayNotMoveOne()
    {
        var sink = n.Static("Sink", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("owned", u.F.Engine));
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var make = n.Static("Make", u.F.Engine, MemberSignature.Nothing);
        var named = UsesFragments.Ref(e);
        AsyncExpression lifting(Method called, Expression argument)
        {
            return new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(called, null, argument), u.Pending, isLift: true);
        }

        var moved = lifting(sink, named);
        var lent = lifting(look, UsesFragments.Ref(e));
        var fresh = lifting(sink, UsesFragments.Call(make, null));
        var box = OwnedSlotFragments.Class("Box", new MemberModifiers { IsOwned = true });
        var into = n.Signed(new Constructor("Box", box, [UsesFragments.Taking("owned", u.F.Engine)], default) { DeclaringType = box }, MemberSignature.Nothing);
        var held = UsesFragments.Ref(e);
        var built = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.New(box, into, [held]), u.Pending, isLift: true);
        var bump = n.Method(u.Meter, "Bump", u.F.Int32, MemberSignature.Nothing);
        var counted = new AsyncExpression(
            HandBuiltModel.Node(), UsesFragments.Call(bump, OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats)), u.Pending, isLift: true);

        var kept = Assert.Single(Assert.Single(n.At(lent, HandBuiltModel.Block(LendFragments.Declare(t, lent)))).Uses);

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, named, e)], Assert.Single(n.At(moved, HandBuiltModel.Block(LendFragments.Declare(t, moved)))).Refused);
        Assert.Equal(("e", UseAction.Freeze, t), (UsesFragments.Name(kept.Place), kept.Action, kept.Until));
        Assert.Null(Assert.Single(Assert.Single(n.At(lent.Operand, HandBuiltModel.Block(LendFragments.Declare(t, lent)))).Uses).Until);
        Assert.Equal(["tmp:End"], UsesFragments.Uses(n.At(fresh, HandBuiltModel.Block(LendFragments.Declare(t, fresh)))));
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, held, e)], n.At(built, HandBuiltModel.Block(LendFragments.Declare(t, built)))[0].Refused);
        Assert.Empty(n.At(counted, HandBuiltModel.Block(NestedFragments.Run(u.Await(counted)))));
    }

    [Fact]
    public void AUseNestedUnderTheAsyncFunctorIsRefusedUnlessItLendsAndALeaseItLendsIsHeldByTheTask()
    {
        var sink = n.Static("Sink", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("owned", u.F.Engine));
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var bump = n.Method(u.Meter, "Bump", u.F.Int32, MemberSignature.Nothing);
        var outer = n.Static("Outer", u.F.Int32, MemberSignature.Nothing, new Parameter("n", u.F.Int32), new Parameter("m", u.F.Int32), new Parameter("k", u.F.Int32));
        var moved = UsesFragments.Ref(e);
        var lent = UsesFragments.Ref(e);
        var read = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V);
        var counted = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats);
        AsyncExpression lifting(params Expression[] arguments)
        {
            return new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(outer, null, arguments), u.Pending, isLift: true);
        }

        var taking = lifting(UsesFragments.Call(sink, null, moved), read, HandBuiltModel.Literal(u.F.Int32, 1L));
        var lending = lifting(UsesFragments.Call(look, null, lent), UsesFragments.Call(bump, counted), HandBuiltModel.Literal(u.F.Int32, 1L));
        var awaited = lifting(UsesFragments.Call(look, null, UsesFragments.Ref(e)), HandBuiltModel.Literal(u.F.Int32, 1L), HandBuiltModel.Literal(u.F.Int32, 1L));
        var passed = lifting(UsesFragments.Call(look, null, UsesFragments.Ref(e)), HandBuiltModel.Literal(u.F.Int32, 1L), HandBuiltModel.Literal(u.F.Int32, 1L));

        var held = Assert.Single(n.At(lending, HandBuiltModel.Block(LendFragments.Declare(t, lending))));

        Assert.Equal<RowRefusal>(
            [new RowRefusal(RowReason.Captured, moved, e), new RowRefusal(RowReason.Captured, read, g)],
            Assert.Single(n.At(taking, HandBuiltModel.Block(LendFragments.Declare(t, taking)))).Refused);
        Assert.Equal(["e:Freeze", "g.Stats:Borrow"], UsesFragments.Uses(held));
        Assert.All(held.Uses, use => Assert.Same(t, use.Until));
        Assert.Equal((lent, counted), (held.Uses[0].At, held.Uses[1].At));
        Assert.Empty(held.Refused);
        Assert.Empty(n.At(awaited, HandBuiltModel.Block(NestedFragments.Run(u.Await(awaited)))));
        Assert.Equal<RowRefusal>(
            [new RowRefusal(RowReason.PendingTaskEscapes, passed, new Lending(new Place(e), null))],
            Assert.Single(n.At(passed, UsesFragments.Call(n.Static("Keep", u.F.Int32, MemberSignature.Nothing, new Parameter("task", u.Pending)), null, passed))).Refused);
    }

    [Fact]
    public void ATemporaryMadeUnderAFunctorThatLiftsIsTheTasksOwnAndUnderOneThatDoesNotLiftItIsTheCallers()
    {
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var poll = n.Static("Poll", u.Pending, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var kept = UsesFragments.New(u.F.Engine, null, []);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(look, null, UsesFragments.New(u.F.Engine, null, [])), u.Pending, isLift: true);
        var unlifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(poll, null, kept), u.Pending, isLift: false);
        var bound = LendFragments.Declare(t, lifted);
        var body = HandBuiltModel.Block(bound);

        var late = Assert.Single(n.Walk(HandBuiltModel.Block(LendFragments.Declare(t, unlifted))).Uses);

        Assert.Null(Assert.Single(Assert.Single(n.At(lifted.Operand, body)).Uses).Until);
        Assert.Equal(["tmp:End"], UsesFragments.Uses(n.At(lifted, body)));
        Assert.False(UsesTable.BindsPendingTask(t, n.View(body)));
        Assert.DoesNotContain(n.At(bound, body, FlowStepKind.Declare, t), call => call.Uses.Any(use => use.Action == UseAction.End));
        Assert.Empty(n.Walk(body).Uses);
        Assert.Equal((UseAction.End, new Place(kept), t), (late.Use.Action, late.Use.Place, late.Lent?.Until));
    }

    [Fact]
    public void WhatTheEndOfATemporaryMadeUnderAFunctorThatLiftsReadsFromContextIsHeldByItsTask()
    {
        var reader = OwnedSlotFragments.Class("Reader", new MemberModifiers { IsOwned = true });
        reader.MethodsList.Add(n.Signed(new Method("Drop", u.F.Int32, [], default) { DeclaringType = reader }, NestedFragments.Reading(n.Conn, Holder.Frozen)));
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", reader));
        var c = u.Local("c", n.Conn, Holder.Borrowed);
        AsyncExpression lifting()
        {
            return new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(look, null, UsesFragments.New(reader, null, [])), u.Pending, isLift: true);
        }

        var bound = lifting();
        var awaited = lifting();
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("h", n.Conn)), c, LendFragments.Declare(t, bound), NestedFragments.Run(u.Await(awaited)));

        var held = n.At(bound, scope);
        var settled = n.At(awaited, scope);

        Assert.Equal([["c:Freeze"], ["tmp:End"]], held.Select(UsesFragments.Uses));
        Assert.Equal((t, UseRole.Installed), (held[0].Uses[0].Until, held[0].Uses[0].Role));
        Assert.Equal([["c:Freeze"], ["tmp:End"]], settled.Select(UsesFragments.Uses));
        Assert.Null(settled[0].Uses[0].Until);
    }

    [Fact]
    public void TheTaskOfAFunctorThatLiftsHoldsOneGrantOfEachEnclosingPlaceAtTheStrongestTierAskedOfIt()
    {
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var tune = n.Static("Tune", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed", u.F.Engine));
        var both = n.Static("Both", u.F.Int32, MemberSignature.Nothing, new Parameter("n", u.F.Int32), new Parameter("m", u.F.Int32));
        var mixed = n.Static("Mixed", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed", u.F.Engine), new Parameter("m", u.F.Int32));
        var tuned = UsesFragments.Ref(e);
        var own = UsesFragments.Ref(e);
        var nested = new AsyncExpression(
            HandBuiltModel.Node(), UsesFragments.Call(both, null, UsesFragments.Call(look, null, UsesFragments.Ref(e)), UsesFragments.Call(tune, null, tuned)), u.Pending, isLift: true);
        var direct = new AsyncExpression(
            HandBuiltModel.Node(), UsesFragments.Call(mixed, null, own, UsesFragments.Call(look, null, UsesFragments.Ref(e))), u.Pending, isLift: true);
        Block awaited(AsyncExpression task)
        {
            return HandBuiltModel.Block(
                LendFragments.Declare(e, UsesFragments.New(u.F.Engine, null, [])), LendFragments.Declare(t, task), NestedFragments.Run(u.Await(UsesFragments.Ref(t))));
        }

        var held = Assert.Single(Assert.Single(n.At(nested, awaited(nested))).Uses);
        var lent = Assert.Single(Assert.Single(n.At(direct, awaited(direct))).Uses);

        Assert.Equal((new Place(e), UseAction.Borrow, tuned, t), (held.Place, held.Action, held.At, held.Until));
        Assert.Equal((new Place(e), UseAction.Borrow, own, t), (lent.Place, lent.Action, lent.At, lent.Until));
        Assert.Empty(n.Walk(awaited(nested)).Uses);
        Assert.Empty(n.Walk(awaited(direct)).Uses);
    }

    [Fact]
    public void ALocalNamedInsideItsOwnInitializerIsBoundToNoPendingTaskThere()
    {
        var keep = n.Static("Keep", u.Pending, MemberSignature.Nothing, UsesFragments.Taking("borrowed ref", u.Pending), UsesFragments.Taking("frozen", u.F.Engine));
        var outer = n.Static("Outer", u.F.Int32, MemberSignature.Nothing, new Parameter("task", u.Pending), UsesFragments.Taking("frozen", u.F.Engine));
        var s = u.Local("s", u.Pending);
        var bound = LendFragments.Declare(t, UsesFragments.Call(keep, null, UsesFragments.Ref(t), UsesFragments.Ref(e)));
        var stored = StoreFragments.Assign(UsesFragments.Ref(s), UsesFragments.Ref(u.Local("other", u.Pending)));
        var lifted = LendFragments.Declare(s, new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(outer, null, stored, UsesFragments.Ref(e)), u.Pending, isLift: true));
        var later = UsesFragments.Call(keep, null, UsesFragments.Ref(t), UsesFragments.Ref(e));
        var body = HandBuiltModel.Block(bound, lifted, NestedFragments.Run(later));
        var view = n.View(body);

        Assert.True(UsesTable.BindsPendingTask(t, view));
        Assert.True(UsesTable.BindsPendingTask(s, view));
        Assert.Empty(UsesFragments.Refused(n.At(bound.Initializer!, body)));
        Assert.Empty(UsesFragments.Refused(n.At(stored, body)));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(n.At(later, body)));
    }

    [Fact]
    public void ALambdaInsideALocalsOwnInitializerCapturesNoPendingTaskOfThatLocalAndOneAfterItDoes()
    {
        var keep = n.Static("Keep", u.F.Int32, MemberSignature.Nothing, new Parameter("made", u.Top), UsesFragments.Taking("frozen", u.F.Engine));
        var inside = n.Lambda(NestedFragments.Needing(new Need(t, Holder.ReadonlyRef, AsLeaseArgument: false)));
        var after = n.Lambda(NestedFragments.Needing(new Need(t, Holder.ReadonlyRef, AsLeaseArgument: false)));
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(keep, null, inside, UsesFragments.Ref(e)), u.Pending, isLift: true);
        var body = HandBuiltModel.Block(LendFragments.Declare(t, lifted), NestedFragments.Run(after));

        Assert.True(UsesTable.BindsPendingTask(t, n.View(body)));
        Assert.Empty(n.At(inside, body));
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.PendingTaskEscapes, after, new Lending(new Place(e), null))], Assert.Single(n.At(after, body)).Refused);
    }

    [Fact]
    public void ANameBoundUnderAFunctorNestedInTheOperandOfAFunctorThatLiftsIsNoEnclosingPlaceOfTheOuterTask()
    {
        var f = u.Local("f", u.F.Engine, Holder.Frozen);
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var outer = n.Static("Outer", u.F.Int32, MemberSignature.Nothing, new Parameter("n", u.F.Int32), new Parameter("m", u.F.Int32));
        var wrap = n.Static("Wrap", u.F.Int32, MemberSignature.Nothing, new Parameter("task", u.Pending));
        var test = new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(e), new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, f), u.F.Int32);
        var inner = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(outer, null, test, UsesFragments.Call(look, null, UsesFragments.Ref(f))), u.Pending, isLift: true);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(wrap, null, inner), u.Pending, isLift: true);

        var made = n.At(lifted, HandBuiltModel.Block(LendFragments.Declare(t, lifted)))[0];

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, test.Scrutinee, e)], made.Refused);
        Assert.Empty(made.Uses);
    }

    [Fact]
    public void TheTaskOfAFunctorThatDoesNotLiftHoldsEachLeaseNestedUnderItsOperandAsAGrantOfItsOwn()
    {
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var tune = n.Static("Tune", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed", u.F.Engine));
        var poll = n.Static("Poll", u.Pending, MemberSignature.Nothing, new Parameter("n", u.F.Int32), new Parameter("m", u.F.Int32));
        var unlifted = new AsyncExpression(
            HandBuiltModel.Node(), UsesFragments.Call(poll, null, UsesFragments.Call(look, null, UsesFragments.Ref(e)), UsesFragments.Call(tune, null, UsesFragments.Ref(e))), u.Pending, isLift: false);

        var held = Assert.Single(n.At(unlifted, HandBuiltModel.Block(LendFragments.Declare(t, unlifted))));

        Assert.Equal(["e:Freeze", "e:Borrow"], UsesFragments.Uses(held));
        Assert.All(held.Uses, use => Assert.Same(t, use.Until));
    }

    [Fact]
    public void AStructFieldAMemberOnlyReadsInPlaceUnderTheAsyncFunctorIsLentToTheTaskAsAView()
    {
        var peek = n.Method(u.Meter, "Peek", u.F.Int32, NestedFragments.Level(ThisTier.ReadonlyRef));
        var outer = n.Static("Outer", u.F.Int32, MemberSignature.Nothing, new Parameter("n", u.F.Int32));
        var viewed = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(outer, null, UsesFragments.Call(peek, viewed)), u.Pending, isLift: true);

        var held = Assert.Single(n.At(lifted, HandBuiltModel.Block(LendFragments.Declare(t, lifted))));
        var lent = Assert.Single(held.Uses);

        Assert.Equal(("g.Stats", UseAction.LiveView), (UsesFragments.Name(lent.Place), lent.Action));
        Assert.Same(t, lent.Until);
        Assert.Same(viewed, lent.At);
        Assert.Empty(held.Refused);
    }

    [Fact]
    public void ANameAPatternUnderTheAsyncFunctorBindsIsTheTasksOwnAndBindingItFromAnEnclosingValueIsNoLeaseArgument()
    {
        var f = u.Local("f", u.F.Engine, Holder.Frozen);
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var outer = n.Static("Outer", u.F.Int32, MemberSignature.Nothing, new Parameter("n", u.F.Int32), new Parameter("m", u.F.Int32));
        var test = new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(e), new TypeTestPattern(HandBuiltModel.Node(), u.F.Engine, f), u.F.Int32);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(outer, null, test, UsesFragments.Call(look, null, UsesFragments.Ref(f))), u.Pending, isLift: true);

        var calls = n.At(lifted, HandBuiltModel.Block(LendFragments.Declare(t, lifted)));
        var made = calls[0];

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, test.Scrutinee, e)], made.Refused);
        Assert.Empty(made.Uses);
        Assert.Equal<object>([f], Assert.Single(calls[1..]).Releases);
    }

    [Fact]
    public void ALocalIsBoundToAPendingTaskWhateverMakesTheTaskThatHoldsAGrant()
    {
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var box = OwnedSlotFragments.Class("Box", new MemberModifiers { IsOwned = true });
        var into = n.Signed(new Constructor("Box", box, [new Parameter("n", u.F.Int32)], default) { DeclaringType = box }, MemberSignature.Nothing);
        var keep = n.Static("Keep", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed ref", u.Pending));
        var spawned = u.Local("spawned", u.Pending);
        var built = u.Local("built", u.Pending);
        var idle = u.Local("idle", u.Pending);
        var building = LendFragments.Declare(
            built,
            new AsyncExpression(HandBuiltModel.Node(), UsesFragments.New(box, into, [UsesFragments.Call(look, null, UsesFragments.Ref(e))]), u.Pending, isLift: true));
        Expression[] named = [UsesFragments.Ref(spawned), UsesFragments.Ref(built), UsesFragments.Ref(idle)];
        var body = HandBuiltModel.Block(
            LendFragments.Declare(spawned, n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true))),
            building,
            LendFragments.Declare(idle, n.Spawn()),
            NestedFragments.Run(UsesFragments.Call(keep, null, named[0])),
            NestedFragments.Run(UsesFragments.Call(keep, null, named[1])),
            NestedFragments.Run(UsesFragments.Call(keep, null, named[2])));
        var view = n.View(body);

        Assert.True(UsesTable.BindsPendingTask(spawned, view));
        Assert.True(UsesTable.BindsPendingTask(built, view));
        Assert.False(UsesTable.BindsPendingTask(idle, view));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(n.At(((ExpressionStatement)body.Statements[3]).Expression, body)));
        Assert.Equal([RowReason.PendingTaskEscapes], UsesFragments.Refused(n.At(((ExpressionStatement)body.Statements[4]).Expression, body)));
        Assert.Empty(UsesFragments.Refused(n.At(((ExpressionStatement)body.Statements[5]).Expression, body)));
        Assert.Contains(n.At(building, body, FlowStepKind.Declare, built), call => call.Uses.Any(use => use is { Action: UseAction.LiveView, Until: var until } && ReferenceEquals(until, built)));
    }

    [Fact]
    public void ALiftedTaskIsAValueOfItsOwnAndAnUnliftedOneIsItsOperand()
    {
        var make = n.Static("Make", u.F.Engine, MemberSignature.Nothing);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(make, null), u.Pending, isLift: true);
        var kept = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(make, null), u.F.Engine, isLift: false);

        Assert.Equal(StandsAs.Copy, UsesTable.Operand(lifted, n.View(lifted)).As);
        Assert.Equal(new Place(kept.Operand), Assert.Single(UsesTable.Operand(kept, n.View(kept)).Places));
    }

    [Fact]
    public void ALambdaThatNeedsAnEnclosingOwnedValueCapturesItOnceWhereItIsMade()
    {
        var lambda = n.Lambda(NestedFragments.Needing(new Need(g, Holder.Frozen, AsLeaseArgument: true), new Need(g, Holder.Borrowed, AsLeaseArgument: false)));

        var made = Assert.Single(n.At(lambda));

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, lambda, g)], made.Refused);
        Assert.Empty(made.Uses);
        Assert.Equal("Copy", u.Stood(lambda));
        Assert.Empty(n.At(n.Lambda(MemberSignature.Nothing)));
    }

    [Fact]
    public void ALambdaWithALevelOnThisOrAReadFromContextCapturesThem()
    {
        var uses = n.Lambda(NestedFragments.Level(ThisTier.ReadonlyRef));
        var reads = n.Lambda(NestedFragments.Reading(n.Conn, Holder.Frozen));
        var counts = n.Lambda(NestedFragments.Reading(u.F.Int32, Holder.Frozen));

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, uses, BodyView.ThisRoot)], Assert.Single(n.At(uses)).Refused);
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, reads, n.Conn)], Assert.Single(n.At(reads)).Refused);
        Assert.Empty(n.At(counts));
    }

    [Fact]
    public void ACaptureOfTheLocalAPendingTaskIsBoundToEscapes()
    {
        var poll = n.Method(u.Gauge, "Poll", u.Pending, NestedFragments.Level(ThisTier.Frozen));
        var lambda = n.Lambda(NestedFragments.Needing(new Need(t, Holder.ReadonlyRef, AsLeaseArgument: false)));
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), UsesFragments.Ref(t), u.Drop, u.Top);
        var body = HandBuiltModel.Block(LendFragments.Declare(t, UsesFragments.Call(poll, UsesFragments.Ref(g))), NestedFragments.Run(lambda), NestedFragments.Run(named));

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.PendingTaskEscapes, lambda, new Lending(new Place(g), null))], Assert.Single(n.At(lambda, body)).Refused);
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.PendingTaskEscapes, named.Receiver!, new Lending(new Place(g), null))], Assert.Single(n.At(named, body)).Refused);
        Assert.Empty(n.At(n.Lambda(NestedFragments.Needing(new Need(u.Local("s", u.Pending), Holder.ReadonlyRef, AsLeaseArgument: false)))));
    }

    [Fact]
    public void ACaptureOfTheLocalAnAsyncBlocksTaskIsBoundToEscapesWhereThatTaskHoldsAGrant()
    {
        var s = u.Local("s", u.Pending);
        var lambda = n.Lambda(NestedFragments.Needing(new Need(t, Holder.ReadonlyRef, AsLeaseArgument: false)));
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), UsesFragments.Ref(t), u.Drop, u.Top);
        var idle = n.Lambda(NestedFragments.Needing(new Need(s, Holder.ReadonlyRef, AsLeaseArgument: false)));
        var body = HandBuiltModel.Block(
            LendFragments.Declare(t, n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true))),
            LendFragments.Declare(s, n.Spawn()),
            NestedFragments.Run(lambda),
            NestedFragments.Run(named),
            NestedFragments.Run(idle));

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.PendingTaskEscapes, lambda, new Lending(new Place(g), null))], Assert.Single(n.At(lambda, body)).Refused);
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.PendingTaskEscapes, named.Receiver!, new Lending(new Place(g), null))], Assert.Single(n.At(named, body)).Refused);
        Assert.Empty(n.At(idle, body));
    }

    [Fact]
    public void AnInstanceMemberNamedAsAValueCapturesTheReceiverItIsNamedOn()
    {
        var tune = n.Method(u.Gauge, "Tune", u.F.Int32, NestedFragments.Level(ThisTier.Borrowed));
        var zero = n.Static("Zero", u.F.Int32, MemberSignature.Nothing);
        var print = n.Method(u.Top, "Print", u.F.Int32, NestedFragments.Level(ThisTier.Borrowed));
        FunctionReferenceExpression naming(Method method, Expression? receiver)
        {
            return new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, u.Top);
        }

        var bare = naming(tune, null);
        var on = naming(tune, UsesFragments.Ref(g));
        var self = u.Local("self", u.Gauge, Holder.Borrowed);
        var spin = n.Signed(
            new Method("Spin", u.F.Int32, [], default) { DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null) { Receiver = self } },
            NestedFragments.Level(ThisTier.Borrowed));
        var within = naming(spin, null);

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, bare, BodyView.ThisRoot)], Assert.Single(n.At(bare)).Refused);
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, on.Receiver!, g)], Assert.Single(n.At(on)).Refused);
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, within, self)], Assert.Single(n.At(within)).Refused);
        Assert.Empty(n.At(naming(zero, null)));
        Assert.Empty(n.At(naming(print, UsesFragments.Ref(u.Local("o", u.Top)))));
        Assert.Equal("Copy", u.Stood(bare));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFunctionValueBoundToAFieldCapturesThatField(bool group)
    {
        var outer = u.Local("outer", u.Gauge);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), UsesFragments.Ref(outer), u.Inner.Name, u.F.Engine,
            member: new FieldResult(u.Inner, u.Gauge, []));
        var run = u.Method(u.F.Engine, "Run", u.F.Int32, ThisTier.Borrowed);
        Expression named = group
            ? new MethodGroupExpression(HandBuiltModel.Node(), receiver, run.Name, [run], null)
            : new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, run, u.Top);
        var step = new FlowStep(FlowStepKind.Evaluate, named);
        var view = u.View(named);
        var row = Assert.Single(UsesTable.Of(step, view).SelectMany(call => call.Refused));
        var found = Assert.Single(OwnershipReports.Of(step, new StepRefusals([], [row]), view));

        Assert.Equal(RowReason.Captured, row.Reason);
        Assert.Same(receiver, row.At);
        Assert.Equal(new Place(outer).Field(u.Inner), row.CapturedField);
        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Equal(["the field receiver outer.Inner", "(none)", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], ReportFragments.Args(found));
    }

    [Fact]
    public void AFunctionValueBoundToACoalescingReceiverCapturesTheSelectedReceiver()
    {
        var outer = u.Local("outer", u.Gauge);
        var optional = new UnionType([u.F.Engine, u.F.Model.Type("Void")]);
        var maybeInner = OwnedSlotFragments.Hold(u.Gauge, "MaybeInner", optional);
        var spare = OwnedSlotFragments.Hold(u.Gauge, "Spare", u.F.Engine);
        var left = OwnedSlotFragments.Access(UsesFragments.Ref(outer), maybeInner);
        var right = OwnedSlotFragments.Access(UsesFragments.Ref(outer), spare);
        var receiver = new CoalesceExpression(HandBuiltModel.Node(), left, right, u.F.Engine);
        var run = u.Method(u.F.Engine, "Run", u.F.Int32, ThisTier.Borrowed);
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, run, u.Top);
        var step = new FlowStep(FlowStepKind.Evaluate, named);
        var view = u.View(named);
        var row = Assert.Single(UsesTable.Of(step, view).SelectMany(call => call.Refused));
        var found = Assert.Single(OwnershipReports.Of(step, new StepRefusals([], [row]), view));

        Assert.Equal(new RowRefusal(RowReason.Captured, receiver, outer), row);
        Assert.Equal("MIST0624", found.Descriptor.Number.Value);
        Assert.Same(receiver.Node, found.At);
        Assert.Equal(["the receiver selected by this expression", "(none)", "function value",
            "a function value can be called after the value it captured has been moved or has ended"], ReportFragments.Args(found));
        Assert.True(row.HasReceiverAlternatives);
        Assert.Null(row.CapturedField);
    }

    [Fact]
    public void AMethodNamedAsAValueCapturesWhatItReadsFromContext()
    {
        var fetch = n.Static("Fetch", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), null, fetch, u.Top);

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, named, n.Conn)], Assert.Single(n.At(named)).Refused);
    }

    [Fact]
    public void AMethodNamedAsTheCalleeOfItsOwnCallCapturesNothing()
    {
        var tune = n.Method(u.Gauge, "Tune", u.F.Int32, NestedFragments.Level(ThisTier.Borrowed));
        var call = LendFragments.Call(tune);

        Assert.Empty(n.At(call.Receiver, call));
    }

    [Fact]
    public void AMethodGroupCapturesWhatAnyOfItsCandidatesWould()
    {
        var tune = n.Method(u.Gauge, "Tune", u.F.Int32, NestedFragments.Level(ThisTier.Borrowed));
        var loud = n.Static("Tune", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen), new Parameter("level", u.F.Int32));
        var group = new MethodGroupExpression(HandBuiltModel.Node(), null, "Tune", [tune, loud], null);

        Assert.Equal<RowRefusal>(
            [new RowRefusal(RowReason.Captured, group, BodyView.ThisRoot), new RowRefusal(RowReason.Captured, group, n.Conn)],
            Assert.Single(n.At(group)).Refused);
    }

    [Fact]
    public void ALocalFunctionsNeedsAreRefusedWhereItIsDeclaredAndAValueOfItAddsThisAndContext()
    {
        var function = LendFragments.Local("Helper", u.F.Int32, HandBuiltModel.Block());
        var signature = new MemberSignature(
            ThisTier.Borrowed,
            [new ContextRead(n.Conn, Holder.Frozen)],
            false,
            [new Need(g, Holder.Borrowed, AsLeaseArgument: true), new Need(BodyView.ThisRoot, Holder.Borrowed, AsLeaseArgument: false)]);
        var uses = LendFragments.Local("Reader", u.F.Int32, HandBuiltModel.Block());
        _ = n.Signed(uses.Function, new MemberSignature(ThisTier.ReadonlyRef, [], false, [new Need(BodyView.ThisRoot, Holder.ReadonlyRef, AsLeaseArgument: false)]));
        _ = n.Signed(function.Function, signature);
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), null, function.Function, u.Top);

        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, function, g)], Assert.Single(n.At(function)).Refused);
        Assert.Empty(n.At(uses));
        Assert.Equal<RowRefusal>(
            [new RowRefusal(RowReason.Captured, named, BodyView.ThisRoot), new RowRefusal(RowReason.Captured, named, n.Conn)],
            Assert.Single(n.At(named)).Refused);
    }

    [Fact]
    public void AParameterOfANestedBodyStartsLiveWhereTheBodysGraphIntroducesIt()
    {
        var p = u.Local("p", u.F.Engine);
        var lambda = n.Lambda(MemberSignature.Nothing, null, p);
        var function = LendFragments.Local("Helper", u.F.Int32, HandBuiltModel.Block(), LendFragments.Parameter("q", u.F.Engine, LendFragments.Tier("owned")));

        Assert.Equal<Place>([new Place(p)], Assert.Single(n.At(lambda, kind: FlowStepKind.Introduce, variable: p)).Starts);
        Assert.Equal<Place>([new Place(function.Parameters[0])], Assert.Single(n.At(function, kind: FlowStepKind.Introduce, variable: function.Parameters[0])).Starts);
    }
}
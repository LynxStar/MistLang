using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableNestedWalkTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;
    private readonly LocalVariable h;
    private readonly LocalVariable c;
    private readonly LocalVariable g;

    public UsesTableNestedWalkTests()
    {
        u = n.U;
        h = u.Local("h", n.Conn);
        c = u.Local("c", n.Conn, Holder.Borrowed);
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void AValueInstalledByWithCannotBeMovedInsideItsScopeAndIsUsableAfterIt()
    {
        var e = u.Local("e", u.F.Engine);
        var x = u.Local("x", u.F.Engine, Holder.Borrowed);
        var sink = n.Static("Sink", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("owned", u.F.Engine));
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var moved = UsesFragments.Ref(e);
        var body = HandBuiltModel.Block(
            NestedFragments.With(UsesFragments.Ref(e), x, NestedFragments.Run(UsesFragments.Call(sink, null, moved))),
            NestedFragments.Run(UsesFragments.Call(look, null, UsesFragments.Ref(e))));

        var judged = n.Walk(body);
        var refused = Assert.Single(judged.Uses);

        Assert.Equal((moved, new Place(x), UseAction.Move, Holder.Borrowed), (refused.Use.At, refused.Use.Place, refused.Use.Action, refused.Holder));
        Assert.Empty(judged.Rows);
    }

    [Fact]
    public void AValueWhoseTypeHasADropEndsWithItsScopeSoItsHolderIsMovedAfterIt()
    {
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", n.Conn));
        var after = UsesFragments.Ref(h);
        var body = HandBuiltModel.Block(
            NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.Run(UsesFragments.Call(look, null, UsesFragments.Ref(c)))),
            NestedFragments.Run(UsesFragments.Call(look, null, after)));

        var refused = Assert.Single(n.Walk(body).Uses);

        Assert.Equal((after, new Place(h)), (refused.Use.At, refused.Moved));
    }

    [Fact]
    public void ASecondInstallationInsideAScopeIsRefusedWhereItIsMade()
    {
        var again = UsesFragments.Ref(h);
        var body = HandBuiltModel.Block(NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.With(again, u.Local("b", n.Conn, Holder.Borrowed))));

        var refused = Assert.Single(n.Walk(body).Uses);

        Assert.Equal((again, UseRole.Installed, Holder.Borrowed), (refused.Use.At, refused.Use.Role, refused.Holder));
    }

    [Fact]
    public void AValueLentToAnAsyncBlocksTaskIsNotWritableUntilTheTaskIsAwaited()
    {
        var t = u.Local("t", u.Pending);
        var bump = n.Method(u.Meter, "Bump", u.F.Int32, MemberSignature.Nothing);
        var early = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats);
        var body = HandBuiltModel.Block(
            LendFragments.Declare(t, n.Spawn(new Need(g, Holder.Frozen, AsLeaseArgument: true))),
            NestedFragments.Run(UsesFragments.Call(bump, early)),
            NestedFragments.Run(u.Await(UsesFragments.Ref(t))),
            NestedFragments.Run(UsesFragments.Call(bump, OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats))));

        var refused = Assert.Single(n.Walk(body).Uses);

        Assert.Equal((early, UseAction.Write), (refused.Use.At, refused.Use.Action));
        Assert.Equal((Holder.Frozen, t), (refused.Lent?.Tier, refused.Lent?.Until));
    }

    [Fact]
    public void AValueLentByACallNestedUnderTheAsyncFunctorStaysLentUntilTheTaskIsAwaited()
    {
        var t = u.Local("t", u.Pending);
        var e = u.Local("e", u.F.Engine);
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        var tune = n.Static("Tune", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed", u.F.Engine));
        var outer = n.Static("Outer", u.F.Int32, MemberSignature.Nothing, new Parameter("n", u.F.Int32));
        var early = UsesFragments.Ref(e);
        var lifted = new AsyncExpression(HandBuiltModel.Node(), UsesFragments.Call(outer, null, UsesFragments.Call(look, null, UsesFragments.Ref(e))), u.Pending, isLift: true);
        var body = HandBuiltModel.Block(
            LendFragments.Declare(t, lifted),
            NestedFragments.Run(UsesFragments.Call(tune, null, early)),
            NestedFragments.Run(u.Await(UsesFragments.Ref(t))),
            NestedFragments.Run(UsesFragments.Call(tune, null, UsesFragments.Ref(e))));

        var judged = n.Walk(body);
        var refused = Assert.Single(judged.Uses);

        Assert.Equal((early, UseAction.Borrow), (refused.Use.At, refused.Use.Action));
        Assert.Equal((Holder.Frozen, t), (refused.Lent?.Tier, refused.Lent?.Until));
        Assert.Empty(judged.Rows);
    }

    [Fact]
    public void ACallThatReadsAContextValueTwiceAtFrozenIsAllowedAndOnceAtBorrowedBesideAnotherUseOfItIsRefused()
    {
        var look = n.Static("Look", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen), UsesFragments.Taking("frozen", n.Conn));
        var tune = n.Static("Tune", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Borrowed), UsesFragments.Taking("frozen", n.Conn));
        var passed = UsesFragments.Ref(c);
        var changing = UsesFragments.Call(tune, null, passed);
        var body = HandBuiltModel.Block(NestedFragments.With(
            UsesFragments.Ref(h), c, NestedFragments.Run(UsesFragments.Call(look, null, UsesFragments.Ref(c))), NestedFragments.Run(changing)));

        var refused = Assert.Single(n.Walk(body).Uses);

        Assert.Equal((changing, UseAction.Borrow, UseRole.Installed), (refused.Use.At, refused.Use.Action, refused.Use.Role));
        Assert.Same(passed, refused.Beside?.At);
    }

    [Fact]
    public void TwoReadersMayBePendingTogetherAndAReadThatChangesTheValueWaitsForBoth()
    {
        var fetch = n.Static("Fetch", u.Pending, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var bump = n.Static("Bump", u.Pending, NestedFragments.Reading(n.Conn, Holder.Borrowed));
        var a = u.Local("a", u.Pending);
        var b = u.Local("b", u.Pending);
        var early = UsesFragments.Call(bump, null);
        var between = UsesFragments.Call(bump, null);
        var body = HandBuiltModel.Block(NestedFragments.With(
            UsesFragments.Ref(h),
            c,
            LendFragments.Declare(a, UsesFragments.Call(fetch, null)),
            LendFragments.Declare(b, UsesFragments.Call(fetch, null)),
            NestedFragments.Run(u.Await(early)),
            NestedFragments.Run(u.Await(UsesFragments.Ref(a))),
            NestedFragments.Run(u.Await(between)),
            NestedFragments.Run(u.Await(UsesFragments.Ref(b))),
            NestedFragments.Run(u.Await(UsesFragments.Call(bump, null)))));

        var refused = n.Walk(body).Uses;

        Assert.Equal(2, refused.Length);
        Assert.Equal((early, UseAction.Borrow, Holder.Frozen), (refused[0].Use.At, refused[0].Use.Action, refused[0].Lent?.Tier));
        Assert.Equal((between, b), (refused[1].Use.At, refused[1].Lent?.Until));
    }

    [Fact]
    public void AFieldLentToAScopeRestrictsTheValueThatHoldsItUntilTheScopeIsLeft()
    {
        var tune = n.Static("Tune", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed", u.Gauge));
        var inside = UsesFragments.Ref(g);
        var body = HandBuiltModel.Block(
            NestedFragments.With(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner), null, NestedFragments.Run(UsesFragments.Call(tune, null, inside))),
            NestedFragments.Run(UsesFragments.Call(tune, null, UsesFragments.Ref(g))));

        var refused = Assert.Single(n.Walk(body).Uses);

        Assert.Equal((inside, Holder.Frozen), (refused.Use.At, refused.Lent?.Tier));
    }
}
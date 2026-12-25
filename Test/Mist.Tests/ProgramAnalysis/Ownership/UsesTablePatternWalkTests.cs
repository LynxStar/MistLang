using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePatternWalkTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;
    private readonly LocalVariable g;

    public UsesTablePatternWalkTests()
    {
        u = p.U;
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void ANameLendsTheScrutineeForThePatternsScopeAndTheScrutineeIsUsableAgainAfterIt()
    {
        var touch = UsesFragments.Call(u.Static("Touch", p.Boolean, UsesFragments.Taking("borrowed", u.Gauge)), null, UsesFragments.Ref(g));
        var (refused, _, exit) = p.Walk(p.And(p.Is(UsesFragments.Ref(g), Test(u.Gauge, u.Local("n", u.Gauge, Holder.Borrowed))), touch));

        var lent = Assert.Single(refused);

        Assert.Same(touch.Arguments[0], lent.Use.At);
        Assert.Equal(Holder.Borrowed, lent.Lent?.Tier);
        Assert.Null(OwnershipWalk.Judge(exit, new Use(new Place(g), Holder.Owner, UseAction.Borrow, "after")));
    }

    [Fact]
    public void AMovingPatternLeavesItsScrutineeMovedOnTheMatchedPathOnly()
    {
        Expression look()
        {
            return UsesFragments.Call(u.Static("Look", p.Boolean, UsesFragments.Taking("frozen", u.Gauge)), null, UsesFragments.Ref(g));
        }

        IsPatternExpression moving()
        {
            return p.Is(UsesFragments.Ref(g), Test(u.Gauge, u.Local("n", u.Gauge), moves: true));
        }

        var matched = p.Walk(p.And(moving(), look()));
        var unmatched = p.Walk(p.Or(moving(), look()));

        Assert.Equal(new Place(g), Assert.Single(matched.Uses).Moved);
        Assert.Empty(unmatched.Uses);
        Assert.Equal(new Place(g), OwnershipWalk.Judge(unmatched.Exit, new Use(new Place(g), Holder.Owner, UseAction.Read, "after"))?.Moved);
    }

    [Fact]
    public void ASecondArmsTestOfAScrutineeTheFirstArmMovedIsRefused()
    {
        var check = UsesFragments.Call(u.Static("Check", p.Boolean), null);
        var moving = Arm(Test(u.Gauge, u.Local("n", u.Gauge), moves: true), HandBuiltModel.Literal(u.F.Int32, 1L), check);
        var scrutinee = UsesFragments.Ref(g);

        var refused = Assert.Single(p.Walk(Switch(scrutinee, u.F.Int32, moving, Arm(Test(u.Gauge), HandBuiltModel.Literal(u.F.Int32, 2L)))).Uses);

        Assert.Same(scrutinee, refused.Use.At);
        Assert.Equal(UseAction.Read, refused.Use.Action);
        Assert.Equal(new Place(g), refused.Moved);
    }

    [Fact]
    public void ACopyableNameOverAnOwnedUnionLendsNothing()
    {
        var x = u.Local("x", new UnionType([u.Gauge, u.F.Int32]));
        var touch = UsesFragments.Call(u.Static("Touch", p.Boolean, UsesFragments.Taking("borrowed", x.Type)), null, UsesFragments.Ref(x));

        Assert.Empty(p.Walk(p.And(p.Is(UsesFragments.Ref(x), Test(u.F.Int32, u.Local("i", u.F.Int32, Holder.Borrowed))), touch)).Uses);
    }

    [Fact]
    public void AMovingPatternOnAFieldIsRefusedByTheHolderTable()
    {
        var inner = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner);
        var (refused, rows, _) = p.Walk(p.Is(inner, Test(u.F.Engine, u.Local("e", u.F.Engine), moves: true)));

        var move = Assert.Single(refused);

        Assert.Equal(UseAction.Move, move.Use.Action);
        Assert.Equal(Holder.Owner, move.Holder);
        Assert.Empty(rows);
    }

    [Fact]
    public void AGetterTheSubpatternCallsIsJudgedByTheLeaseItIsCalledThrough()
    {
        var f = u.Local("f", u.Gauge, Holder.Frozen);
        var counted = On(u.Property(u.Gauge, "Counted", u.F.Int32, ThisTier.Borrowed), u.Gauge, p.Three());
        var limit = On(u.Property(u.Gauge, "Limit", u.F.Int32, ThisTier.ReadonlyRef), u.Gauge, p.Three());

        var refused = Assert.Single(p.Walk(p.Is(UsesFragments.Ref(f), Members(u.Gauge, null, counted, limit))).Uses);

        Assert.Equal(Holder.Frozen, refused.Holder);
        Assert.Equal(UseRole.Receiver, refused.Use.Role);
    }

    [Fact]
    public void AMovingTuplePatternReadsItsElementsBeforeItMovesTheScrutinee()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var t = u.Local("t", pair);
        var tuple = Tuple(pair, u.Local("w", pair), true, Any(u.F.Engine), p.Three());
        var touch = UsesFragments.Call(u.Static("Touch", p.Boolean, UsesFragments.Taking("frozen", pair)), null, UsesFragments.Ref(t));

        var (refused, _, _) = p.Walk(p.And(p.Is(UsesFragments.Ref(t), tuple), touch));

        Assert.Equal([touch.Arguments[0]], refused.Select(refusal => refusal.Use.At));
    }

    [Fact]
    public void AMemberBoundByAPatternIsReportedOnceAsTheRowsOwnRefusal()
    {
        var named = Any(u.F.Engine, u.Local("e", u.F.Engine, Holder.Borrowed));

        var (refused, rows, _) = p.Walk(p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.Inner, u.Gauge, named))));

        Assert.Empty(refused);
        Assert.Equal([RowReason.MemberBoundByPattern], rows.Select(row => row.Reason));
    }
}
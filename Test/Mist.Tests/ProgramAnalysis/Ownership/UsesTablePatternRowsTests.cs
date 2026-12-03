using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePatternRowsTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;
    private readonly LocalVariable g;

    public UsesTablePatternRowsTests()
    {
        u = p.U;
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void TheTestReadsItsScrutineeAtItsRunAndNothingWhenItYieldsItsResult()
    {
        var test = p.Is(UsesFragments.Ref(g), Test(u.Gauge));

        Assert.Equal(["g:Read"], UsesFragments.Uses(p.At(test, test, FlowStepKind.Run)));
        Assert.Empty(p.At(test, test, FlowStepKind.Evaluate));
        Assert.Equal(StandsAs.Copy, u.Operand(test).As);
    }

    [Fact]
    public void ACopyIsNotReadAgainByTheTestAndATemporaryIs()
    {
        var copy = p.Is(HandBuiltModel.Literal(u.F.Int32, 5L), Test(u.F.Int32));
        var made = p.Is(UsesFragments.Call(u.Static("Make", u.Gauge), null), Test(u.Gauge));

        Assert.Empty(p.At(copy, copy, FlowStepKind.Run));
        Assert.Equal(["tmp:Read"], UsesFragments.Uses(p.At(made, made, FlowStepKind.Run)));
    }

    [Fact]
    public void ANameOverAPlaceIsGrantedFromTheScrutineeAtItsTierUntilItsScopeEnds()
    {
        Call bound(Holder tier)
        {
            var n = u.Local("n", u.Gauge, tier);
            var pattern = Test(u.Gauge, n);
            var call = Assert.Single(p.At(pattern, p.Is(UsesFragments.Ref(g), pattern), FlowStepKind.Bind));

            Assert.Same(n, Assert.Single(call.Uses).Until);
            Assert.Equal(new Place(n), Assert.Single(call.Starts));
            return call;
        }

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(bound(Holder.Borrowed)));
        Assert.Equal(["g:Freeze"], UsesFragments.Uses(bound(Holder.Frozen)));
        Assert.Equal(["g:LiveView"], UsesFragments.Uses(bound(Holder.ReadonlyRef)));
    }

    [Fact]
    public void ANameHeldAboveBorrowedIsLentAtBorrowed()
    {
        var pattern = Test(u.Gauge, u.Local("n", u.Gauge, Holder.Owner));

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(p.At(pattern, p.Is(UsesFragments.Ref(g), pattern), FlowStepKind.Bind)));
    }

    [Fact]
    public void ANameOverATemporaryTakesItAndOwnsIt()
    {
        var n = u.Local("n", u.Gauge, Holder.Owner);
        var pattern = Test(u.Gauge, n);
        var call = Assert.Single(p.At(pattern, p.Is(UsesFragments.Call(u.Static("Make", u.Gauge), null), pattern), FlowStepKind.Bind));

        Assert.Equal(["tmp:Move"], UsesFragments.Uses(call));
        Assert.Equal(new Place(n), Assert.Single(call.Starts));
    }

    [Fact]
    public void AMovingPatternMovesItsScrutineeAtItsRunAndItsNameOnlyStartsAtItsBind()
    {
        var n = u.Local("n", u.Gauge, Holder.Owner);
        var pattern = Test(u.Gauge, n, moves: true);
        var test = p.Is(UsesFragments.Ref(g), pattern);
        var bind = Assert.Single(p.At(pattern, test, FlowStepKind.Bind));

        Assert.Equal(["g:Move"], UsesFragments.Uses(p.At(pattern, test, FlowStepKind.Run)));
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(n), Assert.Single(bind.Starts));
    }

    [Fact]
    public void AMovingPatternOnALeaseIsAMoveForTheHolderTableAndNoRowRefusal()
    {
        var f = u.Local("f", u.Gauge, Holder.Frozen);
        var pattern = Test(u.Gauge, u.Local("n", u.Gauge), moves: true);
        var run = p.At(pattern, p.Is(UsesFragments.Ref(f), pattern), FlowStepKind.Run);

        Assert.Equal(Holder.Frozen, Assert.Single(Assert.Single(run).Uses).Holder);
        Assert.Empty(UsesFragments.Refused(run));
    }

    [Fact]
    public void ACatchAllWithANameBindsAsATypeTestDoesAndADiscardBindsNothing()
    {
        var named = Any(u.Gauge, u.Local("v", u.Gauge, Holder.Frozen));
        var discard = Any(u.Gauge);

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(p.At(named, p.Is(UsesFragments.Ref(g), named), FlowStepKind.Bind)));
        Assert.Empty(p.At(discard, p.Is(UsesFragments.Ref(g), discard), FlowStepKind.Bind));
    }

    [Fact]
    public void ASubpatternReadsTheFieldOfItsScrutineeAndANestedOneTheFieldOfThatField()
    {
        var rpm = On(u.F.Rpm, u.F.Engine, p.Three());
        var inner = On(u.Inner, u.Gauge, Members(u.F.Engine, null, rpm));
        var v = On(u.V, u.Gauge, p.Three());
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, v, inner));

        Assert.Equal(["g.V:Read"], UsesFragments.Uses(p.At(v, test, FlowStepKind.Run)));
        Assert.Equal(["g.Inner:Read"], UsesFragments.Uses(p.At(inner, test, FlowStepKind.Run)));
        Assert.Equal(["g.Inner.Rpm:Read"], UsesFragments.Uses(p.At(rpm, test, FlowStepKind.Run)));
    }

    [Fact]
    public void ASubpatternOnAPropertyCallsItsGetterOnTheScrutineeAtTheGettersLevel()
    {
        string[] read(ThisTier level)
        {
            var member = On(u.Property(u.Gauge, "Limit", u.F.Int32, level), u.Gauge, p.Three());

            return UsesFragments.Uses(p.At(member, p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member)), FlowStepKind.Run));
        }

        Assert.Equal(["g:LiveView"], read(ThisTier.ReadonlyRef));
        Assert.Equal(["g:Borrow"], read(ThisTier.Borrowed));
    }

    [Fact]
    public void AGetterThatYieldsAnOwnedValueStartsItRootedAtTheSubpattern()
    {
        var member = On(u.Property(u.Gauge, "Spare", u.F.Engine, ThisTier.ReadonlyRef), u.Gauge, Members(u.F.Engine, null, On(u.F.Rpm, u.F.Engine, p.Three())));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member));

        Assert.Equal(new Place(member), Assert.Single(p.At(member, test, FlowStepKind.Run)[^1].Starts));
        Assert.Equal(StandsAs.Temporary, u.Operand(member, test).As);
    }

    [Fact]
    public void ASubpatternThatTestsAndBindsNothingReadsNothing()
    {
        var member = On(u.V, u.Gauge, Any(u.F.Int32));
        var getter = On(u.Property(u.Gauge, "Limit", u.F.Int32, ThisTier.Borrowed), u.Gauge, Any(u.F.Int32));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member, getter));

        Assert.Empty(p.At(member, test, FlowStepKind.Run));
        Assert.Empty(p.At(getter, test, FlowStepKind.Run));
    }

    [Fact]
    public void ASubpatternThatBindsAnOwnedMemberIsRefusedAndMakesNoUse()
    {
        var named = Any(u.F.Engine, u.Local("e", u.F.Engine, Holder.Frozen));
        var moved = Test(u.F.Engine, u.Local("m", u.F.Engine), moves: true);
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.Inner, u.Gauge, named)));
        var moving = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.Inner, u.Gauge, moved)));

        var bind = p.At(named, test, FlowStepKind.Bind);

        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(bind));
        Assert.Same(named, Assert.Single(bind).Refused[0].At);
        Assert.Empty(UsesFragments.Uses(bind));
        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(p.At(moved, moving, FlowStepKind.Bind)));
        Assert.Empty(p.At(moved, moving, FlowStepKind.Run));
    }

    [Fact]
    public void ASubpatternThatBindsACopyableMemberIsNeitherRefusedNorAGrant()
    {
        var named = Any(u.F.Int32, u.Local("v", u.F.Int32));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.V, u.Gauge, named)));

        var bind = Assert.Single(p.At(named, test, FlowStepKind.Bind));

        Assert.Empty(bind.Uses);
        Assert.Empty(bind.Refused);
    }

    [Fact]
    public void APropertyPatternsNameForTheWholeScrutineeIsGrantedFromIt()
    {
        var whole = Members(u.Gauge, u.Local("w", u.Gauge, Holder.Frozen), On(u.V, u.Gauge, p.Three()));

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(p.At(whole, p.Is(UsesFragments.Ref(g), whole), FlowStepKind.Bind)));
    }

    [Fact]
    public void ATupleElementIsReadAtItsRunAndOneThatTestsAndBindsNothingIsNot()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var tuple = Tuple(pair, null, false, Any(u.F.Engine), p.Three());
        var test = p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple);

        Assert.Equal(["t.1:Read"], UsesFragments.Uses(p.At(new TupleElement(tuple, 1), test, FlowStepKind.Run)));
        Assert.Empty(p.At(new TupleElement(tuple, 0), test, FlowStepKind.Run));
    }

    [Fact]
    public void ATupleElementThatBindsAnOwnedValueIsRefused()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var named = Any(u.F.Engine, u.Local("e", u.F.Engine, Holder.Frozen));
        var test = p.Is(UsesFragments.Ref(u.Local("t", pair)), Tuple(pair, null, false, named, Any(u.F.Int32)));

        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(p.At(named, test, FlowStepKind.Bind)));
    }

    [Fact]
    public void AMovingTuplePatternMovesItsScrutineeAndItsNameTakesIt()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var w = u.Local("w", pair);
        var tuple = Tuple(pair, w, true, Any(u.F.Engine), p.Three());
        var test = p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple);

        Assert.Equal(["t:Move"], UsesFragments.Uses(p.At(tuple, test, FlowStepKind.Run)));
        Assert.Equal(new Place(w), Assert.Single(Assert.Single(p.At(tuple, test, FlowStepKind.Bind)).Starts));
    }

    [Fact]
    public void AListPatternReadsTheCountAndEachElementCallsTheIndexerOnTheScrutinee()
    {
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var indexer = u.Indexer(u.Gauge, ThisTier.Frozen);
        var item = new ListPatternElement(p.Three(), false, u.F.Int32);
        var skipped = new ListPatternElement(Any(u.F.Int32), false, u.F.Int32);
        var list = new ListPattern(HandBuiltModel.Node(), [item, skipped], u.Gauge) { Reads = new CountedIndexer(indexer, u.F.Int32, count) };
        var test = p.Is(UsesFragments.Ref(g), list);

        Assert.Equal(["g:LiveView"], UsesFragments.Uses(p.At(list, test, FlowStepKind.Run)));
        Assert.Equal(["g:Freeze"], UsesFragments.Uses(p.At(item, test, FlowStepKind.Run)));
        Assert.Empty(p.At(skipped, test, FlowStepKind.Run));
    }

    [Fact]
    public void ASliceElementCallsTheSlicingMemberAndAnOwnedSliceStartsAtTheElementButIsNotBound()
    {
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var cut = u.Method(u.Gauge, "Slice", u.Gauge, ThisTier.Borrowed, default, new Parameter("start", u.F.Int32), new Parameter("length", u.F.Int32));
        var rest = u.Local("rest", u.Gauge);
        var slice = new ListPatternElement(Any(u.Gauge, rest), true, u.Gauge);
        var list = new ListPattern(HandBuiltModel.Node(), [slice], u.Gauge) { Slice = new CountedSlice(count, null, cut) };
        var test = p.Is(UsesFragments.Ref(g), list);
        var run = p.At(slice, test, FlowStepKind.Run);

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(run));
        Assert.Equal(new Place(slice), Assert.Single(run[^1].Starts));
        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(p.At(slice.Subpattern!, test, FlowStepKind.Bind)));
    }

    [Fact]
    public void AListPatternWhoseReadsTheModelDoesNotRecordCallsNothingOnACopyAndIsUnwrittenOnAnOwnedValue()
    {
        var item = new ListPatternElement(p.Three(), false, u.F.Int32);
        var copy = new ListPattern(HandBuiltModel.Node(), [item], u.Text);
        var owned = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(p.Three(), false, u.F.Int32)], u.Gauge);
        var overCopy = p.Is(UsesFragments.Ref(u.Local("s", u.Text)), copy);
        var overOwned = p.Is(UsesFragments.Ref(g), owned);

        Assert.Empty(p.At(copy, overCopy, FlowStepKind.Run));
        Assert.Empty(p.At(item, overCopy, FlowStepKind.Run));
        _ = Assert.Throws<NotSupportedException>(() => p.At(owned, overOwned, FlowStepKind.Run));
    }

    [Fact]
    public void ACombinatorsOperandsAreMatchedAgainstItsScrutineeAndItMakesNoUseOfItsOwn()
    {
        var a = u.Local("a", u.Gauge, Holder.Frozen);
        var typed = Test(u.Gauge, a);
        var v = On(u.V, u.Gauge, new NegatedPattern(HandBuiltModel.Node(), u.F.Int32, p.Three()));
        var both = new ConjunctionPattern(HandBuiltModel.Node(), u.Gauge, [typed, Members(u.Gauge, null, v)]);
        var test = p.Is(UsesFragments.Ref(g), both);

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(p.At(typed, test, FlowStepKind.Bind)));
        Assert.Equal(["g.V:Read"], UsesFragments.Uses(p.At(v, test, FlowStepKind.Run)));
        Assert.Empty(p.At(both, test, FlowStepKind.Run));
        Assert.Equal(StandsAs.Nothing, u.Operand(both, test).As);
    }

    [Fact]
    public void AnArmsPatternIsMatchedAgainstTheSwitchsScrutinee()
    {
        var typed = Test(u.Gauge, u.Local("n", u.Gauge, Holder.Borrowed));
        var switched = Switch(UsesFragments.Ref(g), u.F.Int32, Arm(typed, HandBuiltModel.Literal(u.F.Int32, 1L)), Arm(Any(u.Gauge), HandBuiltModel.Literal(u.F.Int32, 2L)));

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(p.At(typed, switched, FlowStepKind.Bind)));
    }

    [Fact]
    public void ARefinementsPredicateIsMatchedAgainstTheScrutineeItRefines()
    {
        var v = On(u.V, u.Gauge, p.Three());
        var test = p.Is(UsesFragments.Ref(g), Test(u.Gauge, refinement: Members(u.Gauge, null, v)));

        Assert.Equal(["g.V:Read"], UsesFragments.Uses(p.At(v, test, FlowStepKind.Run)));
    }
}
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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
    public void AConcreteStructPatternBorrowsTheOpenParameterUntilItsNameEnds()
    {
        var open = u.Local("p", LendingConventionTests.Type("owned type parameter"), Holder.Borrowed);
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var name = u.Local("e", plain, Holder.Borrowed);
        var pattern = Test(plain, name);
        var test = p.Is(UsesFragments.Ref(open), pattern);

        var call = Assert.Single(u.At(pattern, test, FlowStepKind.Bind));

        Assert.Equal(["p:Borrow"], UsesFragments.Uses(call));
        Assert.Same(name, Assert.Single(call.Uses).Until);
    }

    [Fact]
    public void TheTestReadsItsScrutineeAtItsRunAndNothingWhenItYieldsItsResult()
    {
        var test = p.Is(UsesFragments.Ref(g), Test(u.Gauge));

        Assert.Equal(["g:Read"], UsesFragments.Uses(u.At(test, test, FlowStepKind.Run)));
        Assert.Empty(u.At(test, test, FlowStepKind.Evaluate));
        Assert.Equal(StandsAs.Copy, u.Operand(test).As);
    }

    [Fact]
    public void ACopyIsNotReadAgainByTheTestAndATemporaryIs()
    {
        var copy = p.Is(HandBuiltModel.Literal(u.F.Int32, 5L), Test(u.F.Int32));
        var made = p.Is(UsesFragments.Call(u.Static("Make", u.Gauge), null), Test(u.Gauge));

        Assert.Empty(u.At(copy, copy, FlowStepKind.Run));
        Assert.Equal(["tmp:Read"], UsesFragments.Uses(u.At(made, made, FlowStepKind.Run)));
    }

    [Fact]
    public void ANameOverAPlaceIsGrantedFromTheScrutineeAtItsTierUntilItsScopeEnds()
    {
        Call bound(Holder tier)
        {
            var n = u.Local("n", u.Gauge, tier);
            var pattern = Test(u.Gauge, n);
            var test = p.Is(UsesFragments.Ref(g), pattern);
            var call = Assert.Single(u.At(pattern, test, FlowStepKind.Bind));
            var use = Assert.Single(call.Uses);

            Assert.Same(n, use.Until);
            Assert.Same(test.Scrutinee, use.At);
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
        var slot = Test(u.Gauge, u.Local("s", u.Gauge, Holder.BorrowedRef));

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(pattern, p.Is(UsesFragments.Ref(g), pattern), FlowStepKind.Bind)));
        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(slot, p.Is(UsesFragments.Ref(g), slot), FlowStepKind.Bind)));
    }

    [Fact]
    public void ANameOverATemporaryTakesItAndOwnsIt()
    {
        var n = u.Local("n", u.Gauge, Holder.Owner);
        var pattern = Test(u.Gauge, n);
        var call = Assert.Single(u.At(pattern, p.Is(UsesFragments.Call(u.Static("Make", u.Gauge), null), pattern), FlowStepKind.Bind));

        Assert.Equal(["tmp:Move"], UsesFragments.Uses(call));
        Assert.Equal(new Place(n), Assert.Single(call.Starts));
    }

    [Fact]
    public void AMovingPatternMovesItsScrutineeAtItsRunAndItsNameOnlyStartsAtItsBind()
    {
        var n = u.Local("n", u.Gauge, Holder.Owner);
        var pattern = Test(u.Gauge, n, moves: true);
        var test = p.Is(UsesFragments.Ref(g), pattern);
        var bind = Assert.Single(u.At(pattern, test, FlowStepKind.Bind));
        var run = u.At(pattern, test, FlowStepKind.Run);

        Assert.Equal(["g:Move"], UsesFragments.Uses(run));
        var move = Assert.Single(Assert.Single(run).Uses);
        Assert.Same(test.Scrutinee, move.At);
        Assert.Equal(new PatternMove(pattern), Assert.IsType<PatternMove>(move.For));
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(n), Assert.Single(bind.Starts));
    }

    [Fact]
    public void AMovingPatternOnALeaseIsAMoveForTheHolderTableAndNoRowRefusal()
    {
        var f = u.Local("f", u.Gauge, Holder.Frozen);
        var pattern = Test(u.Gauge, u.Local("n", u.Gauge), moves: true);
        var run = u.At(pattern, p.Is(UsesFragments.Ref(f), pattern), FlowStepKind.Run);

        Assert.Equal(Holder.Frozen, Assert.Single(Assert.Single(run).Uses).Holder);
        Assert.Empty(UsesFragments.Refused(run));
    }

    [Fact]
    public void ACatchAllWithANameBindsAsATypeTestDoesAndADiscardBindsNothing()
    {
        var named = Any(u.Gauge, u.Local("v", u.Gauge, Holder.Frozen));
        var discard = Any(u.Gauge);

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(u.At(named, p.Is(UsesFragments.Ref(g), named), FlowStepKind.Bind)));
        Assert.Empty(u.At(discard, p.Is(UsesFragments.Ref(g), discard), FlowStepKind.Bind));
    }

    [Fact]
    public void ASubpatternReadsTheFieldOfItsScrutineeAndANestedOneTheFieldOfThatField()
    {
        var rpm = On(u.F.Rpm, u.F.Engine, p.Three());
        var inner = On(u.Inner, u.Gauge, Members(u.F.Engine, null, rpm));
        var v = On(u.V, u.Gauge, p.Three());
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, v, inner));

        Assert.Equal(["g.V:Read"], UsesFragments.Uses(u.At(v, test, FlowStepKind.Run)));
        Assert.Equal(["g.Inner:Read"], UsesFragments.Uses(u.At(inner, test, FlowStepKind.Run)));
        Assert.Equal(["g.Inner.Rpm:Read"], UsesFragments.Uses(u.At(rpm, test, FlowStepKind.Run)));
    }

    [Fact]
    public void ASubpatternOnAPropertyCallsItsGetterOnTheScrutineeAtTheGettersLevel()
    {
        string[] read(ThisTier level)
        {
            var member = On(u.Property(u.Gauge, "Limit", u.F.Int32, level), u.Gauge, p.Three());

            return UsesFragments.Uses(u.At(member, p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member)), FlowStepKind.Run));
        }

        Assert.Equal(["g:LiveView"], read(ThisTier.ReadonlyRef));
        Assert.Equal(["g:Borrow"], read(ThisTier.Borrowed));

        var member = On(u.Property(u.Gauge, "Limit", u.F.Int32, ThisTier.Borrowed), u.Gauge, p.Three());
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member));

        Assert.Same(test.Scrutinee, Assert.Single(u.At(member, test, FlowStepKind.Run)[^1].Uses).At);
    }

    [Fact]
    public void ASubpatternOnAnExtensionPropertyCallsItsGetterAndAnOwnedResultStandsAtTheSubpattern()
    {
        var counted = On(u.Property(u.Gauge, "Counted", u.F.Int32, ThisTier.Borrowed), p.Block, p.Three());
        var spare = On(u.Property(u.Gauge, "Spare", u.F.Engine, ThisTier.ReadonlyRef), p.Block, Members(u.F.Engine, null, On(u.F.Rpm, u.F.Engine, p.Three())));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, counted, spare));
        var stands = u.Operand(spare, test);

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(counted, test, FlowStepKind.Run)));
        Assert.Equal((StandsAs.Temporary, new Place(spare)), (stands.As, Assert.Single(stands.Places)));
    }

    [Fact]
    public void AnInsertedCloneOfTheScrutineeRunsOnceAtTheTestAndNotAgainAtAGetterItsSubpatternCalls()
    {
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Engine, Holder.Borrowed)));
        var limit = On(u.Property(u.F.Engine, "Limit", u.F.Int32, ThisTier.Borrowed), u.F.Engine, p.Three());
        var test = p.Is(clone, Members(u.F.Engine, null, limit));

        Assert.Equal(["b:LiveView", "tmp:Read"], UsesFragments.Uses(u.At(test, test, FlowStepKind.Run)));
        Assert.Equal(["tmp:Borrow"], UsesFragments.Uses(u.At(limit, test, FlowStepKind.Run)));
    }

    [Fact]
    public void AMemberOfAnOwnedUnionNarrowedToACopyIsReadOnTheCopyAndNotOnTheUnion()
    {
        var opened = u.Local("opened", new UnionType([u.Gauge, u.Text]));
        var length = On(new Property("Length", u.F.Int32, default) { DeclaringType = u.Text }, u.Text, p.Three());
        var members = p.Is(UsesFragments.Ref(opened), Members(u.Text, null, length));
        var item = new ListPatternElement(p.Three(), false, u.F.Int32);
        var list = new ListPattern(HandBuiltModel.Node(), [item], u.Text);
        var listed = p.Is(UsesFragments.Ref(opened), new ConjunctionPattern(HandBuiltModel.Node(), u.Text, [Test(u.Text), list]));
        var read = u.At(length, members, FlowStepKind.Run);

        Assert.Empty(UsesFragments.Uses(read));
        Assert.Empty(UsesFragments.Refused(read));
        Assert.Empty(u.At(list, listed, FlowStepKind.Run));
        Assert.Empty(u.At(item, listed, FlowStepKind.Run));
    }

    [Fact]
    public void ACopyableNameOverAnOwnedUnionReadsItAndAMemberOfThatUnionBoundByAPatternIsRefused()
    {
        var union = new UnionType([u.Gauge, u.F.Int32]);
        var pattern = Test(u.F.Int32, u.Local("i", u.F.Int32, Holder.Borrowed));
        var call = Assert.Single(u.At(pattern, p.Is(UsesFragments.Ref(u.Local("x", union)), pattern), FlowStepKind.Bind));
        var named = Test(u.F.Int32, u.Local("k", u.F.Int32));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(OwnedSlotFragments.Hold(u.Gauge, "U", union), u.Gauge, named)));

        Assert.Equal(["x:Read"], UsesFragments.Uses(call));
        Assert.Null(Assert.Single(call.Uses).Until);
        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(u.At(named, test, FlowStepKind.Bind)));
    }

    [Fact]
    public void AFieldOfAStructFieldIsReadInPlace()
    {
        var hits = On(u.Hits, u.Meter, p.Three());
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.Stats, u.Gauge, Members(u.Meter, null, hits))));

        Assert.Equal(["g.Stats.Hits:Read"], UsesFragments.Uses(u.At(hits, test, FlowStepKind.Run)));
    }

    [Fact]
    public void AGetterThatYieldsAnOwnedValueStartsItRootedAtTheSubpattern()
    {
        var member = On(u.Property(u.Gauge, "Spare", u.F.Engine, ThisTier.ReadonlyRef), u.Gauge, Members(u.F.Engine, null, On(u.F.Rpm, u.F.Engine, p.Three())));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member));

        Assert.Equal(new Place(member), Assert.Single(u.At(member, test, FlowStepKind.Run)[^1].Starts));
        Assert.Equal(StandsAs.Temporary, u.Operand(member, test).As);
    }

    [Fact]
    public void ASubpatternThatTestsAndBindsNothingReadsNothing()
    {
        var member = On(u.V, u.Gauge, Any(u.F.Int32));
        var getter = On(u.Property(u.Gauge, "Limit", u.F.Int32, ThisTier.Borrowed), u.Gauge, Any(u.F.Int32));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, member, getter));

        Assert.Empty(u.At(member, test, FlowStepKind.Run));
        Assert.Empty(u.At(getter, test, FlowStepKind.Run));
    }

    [Fact]
    public void ASubpatternThatBindsAnOwnedMemberIsRefusedAndMakesNoUse()
    {
        var e = u.Local("e", u.F.Engine, Holder.Frozen);
        var named = Any(u.F.Engine, e);
        var inner = On(u.Inner, u.Gauge, named);
        var moved = Test(u.F.Engine, u.Local("m", u.F.Engine), moves: true);
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, inner));
        var moving = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.Inner, u.Gauge, moved)));

        var bind = u.At(named, test, FlowStepKind.Bind);

        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(bind));
        Assert.Same(named, Assert.Single(bind).Refused[0].At);
        Assert.Same(inner, Assert.Single(bind).Refused[0].Subject);
        Assert.Equal(new Place(e), Assert.Single(Assert.Single(bind).Starts));
        Assert.Empty(UsesFragments.Uses(bind));
        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(u.At(moved, moving, FlowStepKind.Bind)));
        Assert.Empty(u.At(moved, moving, FlowStepKind.Run));
    }

    [Fact]
    public void ASubpatternThatBindsACopyableMemberIsNeitherRefusedNorAGrant()
    {
        var named = Any(u.F.Int32, u.Local("v", u.F.Int32));
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.V, u.Gauge, named)));

        var bind = Assert.Single(u.At(named, test, FlowStepKind.Bind));

        Assert.Empty(bind.Uses);
        Assert.Empty(bind.Refused);
    }

    [Fact]
    public void APropertyPatternsNameForTheWholeScrutineeIsGrantedFromIt()
    {
        var whole = Members(u.Gauge, u.Local("w", u.Gauge, Holder.Frozen), On(u.V, u.Gauge, p.Three()));

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(u.At(whole, p.Is(UsesFragments.Ref(g), whole), FlowStepKind.Bind)));
    }

    [Fact]
    public void ATupleElementIsReadAtItsRunAndOneThatTestsAndBindsNothingIsNot()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var tuple = Tuple(pair, null, false, Any(u.F.Engine), p.Three());
        var test = p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple);

        Assert.Equal(["t.1:Read"], UsesFragments.Uses(u.At(new TupleElement(tuple, 1), test, FlowStepKind.Run)));
        Assert.Empty(u.At(new TupleElement(tuple, 0), test, FlowStepKind.Run));
    }

    [Fact]
    public void ATupleElementThatBindsAnOwnedValueIsRefused()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var named = Any(u.F.Engine, u.Local("e", u.F.Engine, Holder.Frozen));
        var test = p.Is(UsesFragments.Ref(u.Local("t", pair)), Tuple(pair, null, false, named, Any(u.F.Int32)));

        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(u.At(named, test, FlowStepKind.Bind)));
    }

    [Fact]
    public void AMovingTuplePatternMovesItsScrutineeAndItsNameTakesIt()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var w = u.Local("w", pair);
        var tuple = Tuple(pair, w, true, Any(u.F.Engine), p.Three());
        var test = p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple);

        Assert.Equal(["t:Move"], UsesFragments.Uses(u.At(tuple, test, FlowStepKind.Run)));
        Assert.Equal(new Place(w), Assert.Single(Assert.Single(u.At(tuple, test, FlowStepKind.Bind)).Starts));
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

        var counting = u.At(list, test, FlowStepKind.Run);
        var reading = u.At(item, test, FlowStepKind.Run);

        Assert.Equal(["g:LiveView"], UsesFragments.Uses(counting));
        Assert.Equal(["g:Freeze"], UsesFragments.Uses(reading));
        Assert.Same(test.Scrutinee, Assert.Single(Assert.Single(counting).Uses).At);
        Assert.Same(test.Scrutinee, Assert.Single(Assert.Single(reading).Uses).At);
        Assert.Empty(u.At(skipped, test, FlowStepKind.Run));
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
        var run = u.At(slice, test, FlowStepKind.Run);

        Assert.Equal(["g:LiveView"], UsesFragments.Uses(u.At(list, test, FlowStepKind.Run)));
        Assert.Equal(["g:Borrow"], UsesFragments.Uses(run));
        Assert.Equal(new Place(slice), Assert.Single(run[^1].Starts));
        Assert.Equal([RowReason.MemberBoundByPattern], UsesFragments.Refused(u.At(slice.Subpattern!, test, FlowStepKind.Bind)));
    }

    [Fact]
    public void ASliceThroughARangeIndexerCallsThatIndexer()
    {
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var slice = new ListPatternElement(Any(u.Gauge, u.Local("tail", u.Gauge)), true, u.Gauge);
        var list = new ListPattern(HandBuiltModel.Node(), [slice], u.Gauge) { Slice = new CountedSlice(count, u.Indexer(u.Gauge, ThisTier.Frozen), null) };

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(u.At(slice, p.Is(UsesFragments.Ref(g), list), FlowStepKind.Run)));
    }

    [Fact]
    public void AnElementOrSubpatternMadeOnlyOfDiscardsIsNotRead()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var outer = Tuple(OwnedSlotFragments.Tuple(pair, u.F.Int32), null, false, Tuple(pair, null, false, Any(u.F.Engine), Any(u.F.Int32)), p.Three());
        var discards = On(u.Inner, u.Gauge, new ConjunctionPattern(HandBuiltModel.Node(), u.F.Engine, [Any(u.F.Engine), Any(u.F.Engine)]));

        Assert.Empty(u.At(new TupleElement(outer, 0), p.Is(UsesFragments.Ref(u.Local("t", outer.NarrowedType)), outer), FlowStepKind.Run));
        Assert.Empty(u.At(discards, p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, discards)), FlowStepKind.Run));
    }

    [Fact]
    public void AnIndexerThatTakesTheIndexItselfIsCalledAfterTheCountAndOneWithNoCountIsCalledAlone()
    {
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var indexer = u.Indexer(u.Gauge, ThisTier.Frozen, new Parameter("at", u.F.Model.Type("Index")));
        var item = new ListPatternElement(p.Three(), false, u.F.Int32);
        var list = new ListPattern(HandBuiltModel.Node(), [item], u.Gauge) { Indexer = indexer, CountMember = new PropertyResult(count, u.Gauge, []) };
        var test = p.Is(UsesFragments.Ref(g), list);
        var lone = new ListPatternElement(p.Three(), false, u.F.Int32);
        var uncounted = new ListPattern(HandBuiltModel.Node(), [lone], u.Gauge) { Indexer = indexer };
        var alone = p.Is(UsesFragments.Ref(g), uncounted);

        var called = u.At(lone, alone, FlowStepKind.Run);

        Assert.Equal(["g:LiveView"], UsesFragments.Uses(u.At(list, test, FlowStepKind.Run)));
        Assert.Equal(["g:Freeze"], UsesFragments.Uses(u.At(item, test, FlowStepKind.Run)));
        Assert.Empty(u.At(uncounted, alone, FlowStepKind.Run));
        Assert.Equal(["g:Freeze"], UsesFragments.Uses(called));
        Assert.Empty(UsesFragments.Refused(called));
    }

    [Fact]
    public void AnOwnedElementADeclaredIndexerYieldsStandsAtTheElementAndOneTheTargetReadsNamesNoPlace()
    {
        var v = On(u.V, u.Gauge, p.Three());
        var item = new ListPatternElement(Members(u.Gauge, null, v), false, u.Gauge);
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var list = new ListPattern(HandBuiltModel.Node(), [item], u.Gauge) { Indexer = u.Indexer(u.Gauge, ThisTier.Frozen), CountMember = new PropertyResult(count, u.Gauge, []) };
        var test = p.Is(UsesFragments.Ref(g), list);
        var supplied = new ListPatternElement(Members(u.Gauge, null, On(u.V, u.Gauge, p.Three())), false, u.Gauge);
        var unrecorded = p.Is(UsesFragments.Ref(g), new ListPattern(HandBuiltModel.Node(), [supplied], u.Gauge));

        var stands = u.Operand(item, test);
        var read = u.At(v, test, FlowStepKind.Run);

        Assert.Equal((StandsAs.Temporary, new Place(item)), (stands.As, Assert.Single(stands.Places)));
        Assert.Equal(new Place(item), Assert.Single(u.At(item, test, FlowStepKind.Run)[^1].Starts));
        Assert.Equal(["tmp.V:Read"], UsesFragments.Uses(read));
        Assert.Same(item, Assert.Single(Assert.Single(read).Uses).Place.Root);
        Assert.Empty(u.Operand(supplied, unrecorded).Places);
    }

    [Fact]
    public void AListPatternTheTargetReadsIsRefusedOnAnOwnedValueAndCallsNothingOnACopy()
    {
        var item = new ListPatternElement(p.Three(), false, u.F.Int32);
        var copy = new ListPattern(HandBuiltModel.Node(), [item], u.Text);
        var held = new ListPatternElement(p.Three(), false, u.F.Int32);
        var owned = new ListPattern(HandBuiltModel.Node(), [held], u.Gauge);
        var overCopy = p.Is(UsesFragments.Ref(u.Local("s", u.Text)), copy);
        var overOwned = p.Is(UsesFragments.Ref(g), owned);

        var counting = u.At(owned, overOwned, FlowStepKind.Run);
        var reading = u.At(held, overOwned, FlowStepKind.Run);

        Assert.Empty(u.At(copy, overCopy, FlowStepKind.Run));
        Assert.Empty(u.At(item, overCopy, FlowStepKind.Run));
        Assert.Equal([RowReason.ClrMemberOnOwnedValue], UsesFragments.Refused(counting));
        Assert.Equal([RowReason.ClrMemberOnOwnedValue], UsesFragments.Refused(reading));
        Assert.Same(overOwned.Scrutinee, Assert.Single(counting).Refused[0].At);
        Assert.Empty(UsesFragments.Uses(counting));
        Assert.Empty(UsesFragments.Uses(reading));
    }

    [Fact]
    public void AListPatternTheTargetReadsOverAStructFieldReadsThatFieldInPlace()
    {
        var item = new ListPatternElement(p.Three(), false, u.F.Int32);
        var slice = new ListPatternElement(Any(u.Meter, u.Local("rest", u.Meter)), true, u.Meter);
        var list = new ListPattern(HandBuiltModel.Node(), [item, slice], u.Meter);
        var test = p.Is(UsesFragments.Ref(g), Members(u.Gauge, null, On(u.Stats, u.Gauge, list)));

        var counting = u.At(list, test, FlowStepKind.Run);

        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(counting));
        Assert.Equal(UseRole.Receiver, Assert.Single(Assert.Single(counting).Uses).Role);
        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(u.At(item, test, FlowStepKind.Run)));
        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(u.At(slice, test, FlowStepKind.Run)));
        Assert.Empty(UsesFragments.Refused(counting));
    }

    [Fact]
    public void AStructNarrowedOutOfAnOwnedUnionIsReadWhereTheUnionIsHeldAndIsNoOwnedReceiver()
    {
        var opened = u.Local("opened", new UnionType([u.Gauge, u.Meter]));
        var list = new ListPattern(HandBuiltModel.Node(), [new ListPatternElement(p.Three(), false, u.F.Int32)], u.Meter);
        var test = p.Is(UsesFragments.Ref(opened), new ConjunctionPattern(HandBuiltModel.Node(), u.Meter, [Test(u.Meter), list]));

        var counting = u.At(list, test, FlowStepKind.Run);

        Assert.Equal(["opened:Read"], UsesFragments.Uses(counting));
        Assert.Empty(UsesFragments.Refused(counting));
    }

    [Fact]
    public void ACombinatorsOperandsAreMatchedAgainstItsScrutineeAndItMakesNoUseOfItsOwn()
    {
        var a = u.Local("a", u.Gauge, Holder.Frozen);
        var typed = Test(u.Gauge, a);
        var v = On(u.V, u.Gauge, new NegatedPattern(HandBuiltModel.Node(), u.F.Int32, p.Three()));
        var both = new ConjunctionPattern(HandBuiltModel.Node(), u.Gauge, [typed, Members(u.Gauge, null, v)]);
        var test = p.Is(UsesFragments.Ref(g), both);

        Assert.Equal(["g:Freeze"], UsesFragments.Uses(u.At(typed, test, FlowStepKind.Bind)));
        Assert.Equal(["g.V:Read"], UsesFragments.Uses(u.At(v, test, FlowStepKind.Run)));
        Assert.Empty(u.At(both, test, FlowStepKind.Run));
        Assert.Equal(StandsAs.Nothing, u.Operand(both, test).As);
    }

    [Fact]
    public void AnArmsPatternIsMatchedAgainstTheSwitchsScrutinee()
    {
        var typed = Test(u.Gauge, u.Local("n", u.Gauge, Holder.Borrowed));
        var switched = Switch(UsesFragments.Ref(g), u.F.Int32, Arm(typed, HandBuiltModel.Literal(u.F.Int32, 1L)), Arm(Any(u.Gauge), HandBuiltModel.Literal(u.F.Int32, 2L)));

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(typed, switched, FlowStepKind.Bind)));
    }

    [Fact]
    public void ARefinementsPredicateReadsTheScrutineeOfItsOwnTestAndNothingOverACopy()
    {
        var h = u.Local("h", u.Gauge);
        var first = On(u.V, u.Gauge, p.Three());
        var second = On(u.V, u.Gauge, p.Three());
        var both = p.And(
            p.Is(UsesFragments.Ref(g), Test(u.Gauge, refinement: Members(u.Gauge, null, first))),
            p.Is(UsesFragments.Ref(h), Test(u.Gauge, refinement: Members(u.Gauge, null, second))));
        var length = On(u.Property(u.Text, "Length", u.F.Int32, ThisTier.Borrowed), u.Text, p.Three());
        var copy = p.Is(UsesFragments.Ref(u.Local("s", u.Text)), Test(u.Text, refinement: Members(u.Text, null, length)));

        Assert.Equal(["g.V:Read"], UsesFragments.Uses(u.At(first, both, FlowStepKind.Run)));
        Assert.Equal(["h.V:Read"], UsesFragments.Uses(u.At(second, both, FlowStepKind.Run)));
        Assert.Empty(UsesFragments.Uses(u.At(length, copy, FlowStepKind.Run)));
    }

    [Fact]
    public void AGetterUnderARefinementsPredicateIsACallOnTheScrutineeOfItsOwnTest()
    {
        var limit = u.Property(u.Gauge, "Limit", u.F.Int32, ThisTier.Borrowed);
        var first = On(limit, u.Gauge, p.Three());
        var second = On(limit, u.Gauge, p.Three());
        var named = p.Is(UsesFragments.Ref(u.Local("h", u.Gauge)), Test(u.Gauge, u.Local("n", u.Gauge, Holder.Frozen), refinement: Members(u.Gauge, null, second)));
        var both = p.And(p.Is(UsesFragments.Ref(g), Test(u.Gauge, refinement: Members(u.Gauge, null, first))), named);

        var called = u.At(second, both, FlowStepKind.Run);

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(first, both, FlowStepKind.Run)));
        Assert.Equal(["h:Borrow"], UsesFragments.Uses(called));
        Assert.Same(named.Scrutinee, Assert.Single(called[^1].Uses).At);
    }

    [Fact]
    public void TheRefinementOfAMovingTestReadsTheScrutineeBeforeTheTestMovesIt()
    {
        var moving = Test(u.Gauge, u.Local("n", u.Gauge), moves: true, refinement: Members(u.Gauge, null, On(u.V, u.Gauge, p.Three())));

        var (uses, rows, _) = p.Walk(p.Is(UsesFragments.Ref(g), moving));

        Assert.Empty(uses);
        Assert.Empty(rows);
    }
}
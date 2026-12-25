using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.StoreFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableStoreRowsTests
{
    private readonly StoreFragments f = new();
    private readonly UsesFragments u;
    private readonly LocalVariable a;
    private readonly LocalVariable b;
    private readonly LocalVariable g;

    public UsesTableStoreRowsTests()
    {
        u = f.U;
        a = u.Local("a", u.F.Engine);
        b = u.Local("b", u.F.Engine);
        g = u.Local("g", u.Gauge);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AGetterCanOnlyCopyTheSlotItsCallerProved(bool sameSlot, bool optional)
    {
        var types = new OwnedTypeArgumentShapes();
        var slot = types.BoxParameter;
        var held = sameSlot ? slot : (TypeParameter)types.Of("owned-parameter");
        IMistType elementType = optional ? new UnionType([held, types.Void]) : held;
        var array = u.Local("array", types.ArrayOf(elementType));
        var element = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(array), f.One(), elementType);
        var view = f.View(element) with { ReadCondition = slot };

        var rows = UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, element), view);
        Assert.Equal(sameSlot, rows.All(row => row.Refused.IsEmpty));
        Assert.Equal(sameSlot ? StandsAs.Copy : StandsAs.Places, UsesTable.Operand(element, view).As);
    }

    [Fact]
    public void OnlyExchangeCanReplaceAnOccupiedOwnedArrayElement()
    {
        var array = u.Local("array", new ConstructedType(u.F.Model.Type("Array<,>"), [u.F.Engine, new LiftedType(u.F.Int32, 2L)]));
        var element = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(array), f.One(), u.F.Engine);
        var store = Assign(element, UsesFragments.Ref(a));
        var replace = Replace(element, UsesFragments.Ref(a));

        var refusal = Assert.Single(Assert.Single(f.At(store)).Refused);
        Assert.Equal(RowReason.ArrayElementAccess, refusal.Reason);
        Assert.Same(element, refusal.At);
        var exchange = Assert.Single(f.At(replace));
        Assert.Empty(exchange.Refused);
        Assert.Contains(exchange.Uses, use => use.Action == UseAction.Exchange && use.Place.Root == array);
    }

    [Fact]
    public void AnAssignmentToAnOwningSlotMovesItsValueAndReplacesItsTargetAsOneOperation()
    {
        var named = Assign(UsesFragments.Ref(a), UsesFragments.Ref(b));
        var field = Assign(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner), UsesFragments.Ref(b));
        var fresh = Assign(UsesFragments.Ref(a), UsesFragments.New(u.F.Engine, null, []));
        var slot = u.Local("s", u.F.Engine, Holder.BorrowedRef);

        Assert.Equal([["b:Move", "a:Replace"]], f.Told(named));
        Assert.Equal([["b:Move", "g.Inner:Replace"]], f.Told(field));
        Assert.Equal([["tmp:Move", "a:Replace"]], f.Told(fresh));
        Assert.Equal([["b:Move", "s:Replace"]], f.Told(Assign(UsesFragments.Ref(slot), UsesFragments.Ref(b))));
    }

    [Fact]
    public void AnAssignmentFromALeaseNameRunsTheCloneTheBinderPlacedAndWithNoneItsMoveIsTheHolderTablesToRefuse()
    {
        var lease = u.Local("l", u.F.Engine, Holder.Borrowed);
        var cloned = Assign(UsesFragments.Ref(a), new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)));
        var moved = Assign(UsesFragments.Ref(a), UsesFragments.Ref(lease));

        var refused = Assert.Single(f.Walk(moved).Uses);

        Assert.Equal([["l:LiveView", "+tmp"], ["tmp:Move", "a:Replace"]], f.Told(cloned));
        Assert.Equal([["l:Move", "a:Replace"]], f.Told(moved));
        Assert.Empty(UsesFragments.Refused(f.At(moved)));
        Assert.Equal((UseAction.Move, Holder.Borrowed), (refused.Use.Action, refused.Holder));
    }

    [Fact]
    public void AnAssignmentToACopyableFieldWritesThatFieldAndStandsAsACopy()
    {
        var frozen = u.Local("z", u.Gauge, Holder.Frozen);
        var written = Assign(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V), f.One());
        var through = Assign(OwnedSlotFragments.Access(UsesFragments.Ref(frozen), u.V), f.One());

        var refused = Assert.Single(f.Walk(through).Uses);

        Assert.Equal([["g.V:Write"]], f.Told(written));
        Assert.Equal("Copy", f.Stood(written));
        Assert.Empty(f.At(Assign(UsesFragments.Ref(u.Local("n", u.F.Int32)), f.One())));
        Assert.Equal((UseAction.Write, Holder.Frozen), (refused.Use.Action, refused.Holder));
    }

    [Fact]
    public void AnAssignmentToAPropertyOrAnIndexerIsASetterCallOnItsReceiver()
    {
        var level = f.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef);
        var count = f.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var keyed = f.Indexer(u.Gauge, u.F.Int32, ThisTier.Frozen, UsesFragments.Taking("frozen", u.F.Engine));
        var indexer = f.Indexer(u.Gauge, u.F.Int32, ThisTier.Frozen);
        var fromEnd = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), f.One(), u.F.Int32) { Indexer = indexer, FromEnd = new CountedIndexer(indexer, u.F.Int32, count) };
        var worn = new ExtensionPropertyAccessExpression(
            HandBuiltModel.Node(), UsesFragments.Ref(g), f.Property(u.Gauge, "Worn", u.F.Int32, ThisTier.ReadonlyRef), "GaugeExtensions", u.F.Int32);

        Assert.Equal([["g:Borrow"]], f.Told(Assign(UsesFragments.Get(UsesFragments.Ref(g), level), f.One())));
        Assert.Equal([["this:Borrow"]], f.Told(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), level), f.One())));
        Assert.Equal([["g:Borrow"]], f.Told(Assign(worn, f.One())));
        Assert.Equal(
            [["g:Borrow", "a:Freeze"]],
            f.Told(Assign(new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), UsesFragments.Ref(a), u.F.Int32) { Indexer = keyed }, f.One())));
        Assert.Equal([["g:LiveView"], ["g:Borrow"]], f.Told(Assign(fromEnd, f.One())));
    }

    [Fact]
    public void TheValueASetterTakesIsAnArgumentOfItsCall()
    {
        var lease = u.Local("l", u.F.Engine, Holder.Borrowed);
        var motor = f.Property(u.Gauge, "Motor", u.F.Engine, ThisTier.ReadonlyRef);
        var stored = Assign(UsesFragments.Get(UsesFragments.Ref(g), motor), UsesFragments.Ref(a));
        var cloned = Assign(UsesFragments.Get(UsesFragments.Ref(g), motor), new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)));

        var made = Assert.Single(f.At(stored));

        Assert.Equal(["g:Borrow", "!Shared"], StatementUsesFragments.Told(made));
        Assert.Same(stored.Value, Assert.Single(made.Refused).At);
        Assert.Equal([["l:LiveView", "+tmp"], ["g:Borrow", "!Shared"]], f.Told(cloned));
    }

    [Fact]
    public void ASetterRefusesAnOwnedArgumentAtItsOperand()
    {
        var motor = f.Property(u.Gauge, "Motor", u.F.Engine, ThisTier.ReadonlyRef);
        var target = UsesFragments.Get(UsesFragments.Ref(g), motor);
        var source = UsesFragments.New(u.F.Engine, null, []);
        var stored = Assign(target, source);
        var step = new FlowStep(FlowStepKind.Evaluate, stored);
        var view = f.View(stored);
        var walk = new OwnershipWalk(at => UsesTable.Of(at, view));
        var refused = walk.Judge(OwnershipState.Empty, step);

        var row = Assert.Single(refused.Rows);
        var finding = Assert.Single(OwnershipReports.Of(step, refused, view));

        Assert.Same(stored.Value, row.At);
        Assert.Same(source.Node, finding.At);
        Assert.Equal("MIST0621", finding.Descriptor.Number.Value);
    }

    [Fact]
    public void AStoreThatFollowsItsTargetsOwnReadLooksTheTargetUpAgainAndRunsNoneOfItsCallsTwice()
    {
        var lease = u.Local("l", u.Gauge, Holder.Borrowed);
        var level = f.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef);
        var count = f.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var indexer = f.Indexer(u.Gauge, u.F.Int32, ThisTier.Frozen);
        IndexExpression fromEnd()
        {
            return new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), f.One(), u.F.Int32) { Indexer = indexer, FromEnd = new CountedIndexer(indexer, u.F.Int32, count) };
        }

        var counted = Compound(fromEnd(), f.One());
        var copied = Compound(UsesFragments.Get(new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(lease)), level), f.One());

        Assert.Equal([["g:LiveView"], ["g:Freeze"]], f.Told(counted, kind: FlowStepKind.Run));
        Assert.Equal([["g:Borrow"]], f.Told(counted));
        Assert.Equal([["g:Borrow"]], f.Told(Assign(fromEnd(), f.One(), isCoalescing: true)));
        Assert.Equal([["l:LiveView", "+tmp"], ["tmp:LiveView"]], f.Told(copied, kind: FlowStepKind.Run));
        Assert.Equal([["tmp:Borrow"]], f.Told(copied));
    }

    [Fact]
    public void ALeaseNameIsNeverAssignedAndNeitherIsALocalAPendingTaskIsBoundTo()
    {
        var lease = u.Local("l", u.F.Engine, Holder.Frozen);
        var t = u.Local("t", u.Pending);
        var bound = StatementUsesFragments.Declare(t, UsesFragments.Call(f.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g)));
        var again = Assign(UsesFragments.Ref(t), UsesFragments.Ref(u.Local("other", u.Pending)));
        var swapped = Swap(UsesFragments.Ref(t), UsesFragments.Ref(u.Local("spare", u.Pending)));

        Assert.Equal([["!LeaseNameAssigned"]], f.Told(Assign(UsesFragments.Ref(lease), UsesFragments.Ref(b))));
        Assert.Equal(["!LeaseNameAssigned"], f.Told(Compound(UsesFragments.Ref(lease), UsesFragments.Ref(b), f.Plus(u.F.Engine, "frozen", "frozen")))[1]);
        Assert.Equal([["!PendingTaskEscapes"]], f.Told(again, HandBuiltModel.Block(bound, StatementUsesFragments.Run(again))));
        Assert.Equal([["spare:Exchange", "!PendingTaskEscapes"]], f.Told(swapped, HandBuiltModel.Block(bound, StatementUsesFragments.Run(swapped))));
        Assert.Equal(new Lending(new Place(g), null), ReportFactFragments.Subject(f.At(swapped, HandBuiltModel.Block(bound, StatementUsesFragments.Run(swapped)))));
    }

    [Fact]
    public void ALeaseNameAssignmentCarriesTheTierOfTheTarget()
    {
        var lease = UsesFragments.Ref(u.Local("lease", u.F.Engine, Holder.Frozen));
        var row = Assert.Single(f.At(Assign(lease, UsesFragments.Ref(b))).SelectMany(made => made.Refused));

        Assert.Equal(RowReason.LeaseNameAssigned, row.Reason);
        Assert.Same(lease, row.At);
        Assert.Equal(Holder.Frozen, row.Holder);
    }

    [Fact]
    public void AReplaceOrATakeOfALocalAPendingTaskIsBoundToIsRefusedAtItsSlot()
    {
        var t = u.Local("t", u.Pending);
        var bound = StatementUsesFragments.Declare(t, UsesFragments.Call(f.Method(u.Gauge, "Poll", u.Pending, ThisTier.Frozen), UsesFragments.Ref(g)));
        var replaced = Replace(UsesFragments.Ref(t), UsesFragments.Ref(u.Local("spare", u.Pending)));
        var taken = Take(UsesFragments.Ref(t));

        var refilled = Assert.Single(f.At(replaced, HandBuiltModel.Block(bound, StatementUsesFragments.Run(replaced))));
        var emptied = Assert.Single(f.At(taken, HandBuiltModel.Block(bound, StatementUsesFragments.Run(taken))));

        Assert.Equal(["!PendingTaskEscapes"], StatementUsesFragments.Told(refilled));
        Assert.Same(replaced.Slot, Assert.Single(refilled.Refused).At);
        Assert.Equal(new Lending(new Place(g), null), Assert.Single(refilled.Refused).Subject);
        Assert.Equal(["!PendingTaskEscapes"], StatementUsesFragments.Told(emptied));
        Assert.Same(taken.Slot, Assert.Single(emptied.Refused).At);
    }

    [Fact]
    public void AnOwnedValueStoredWhereTheDestinationsTypeIsOrdinaryIsShared()
    {
        var plain = Assign(UsesFragments.Ref(u.Local("o", u.Top)), UsesFragments.Ref(a));
        var seen = Assign(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Seen), UsesFragments.Ref(a));
        var kept = Replace(UsesFragments.Ref(u.Local("p", u.Top)), UsesFragments.Ref(a));
        var element = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("all", u.Top)), f.One(), u.Top);

        Assert.Equal([["!Shared"]], f.Told(plain));
        Assert.Equal([["!Shared"]], f.Told(seen));
        Assert.Equal([["!Shared"]], f.Told(kept));
        Assert.Equal([["!Shared"]], f.Told(Assign(element, UsesFragments.Ref(a))));
        Assert.Same(plain.Value, Assert.Single(Assert.Single(f.At(plain)).Refused).At);
        Assert.Same(u.Seen, ReportFactFragments.Subject(f.At(seen)));
    }

    [Fact]
    public void ACoalescingAssignmentReadsItsTargetForTheTestThenStoresWhereItRuns()
    {
        var level = f.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef);
        var owned = Assign(UsesFragments.Ref(a), UsesFragments.New(u.F.Engine, null, []), isCoalescing: true);
        var set = Assign(UsesFragments.Get(UsesFragments.Ref(g), level), f.One(), isCoalescing: true);

        Assert.Equal([["a:Read"]], f.Told(owned, kind: FlowStepKind.Run));
        Assert.Equal([["tmp:Move", "a:Replace"]], f.Told(owned));
        Assert.Empty(f.At(set, kind: FlowStepKind.Run));
        Assert.Equal([["g:Borrow"]], f.Told(set));
    }

    [Fact]
    public void TheTestOfACoalescingAssignmentRunsBeforeItsValueSoTheValueMayConsumeTheTarget()
    {
        var consume = UsesFragments.Call(u.Static("Consume", u.F.Engine, UsesFragments.Taking("owned", u.F.Engine)), null, UsesFragments.Ref(a));
        var target = UsesFragments.Ref(a);
        var refilled = f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Run(Assign(UsesFragments.Ref(a), consume, isCoalescing: true))));
        var tested = f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink(), null, UsesFragments.Ref(a))),
            StatementUsesFragments.Run(Assign(target, UsesFragments.New(u.F.Engine, null, []), isCoalescing: true))));

        var refused = Assert.Single(tested.Uses);

        Assert.True(refilled.IsClean);
        Assert.Equal((target, UseAction.Read, new Place(a)), (refused.Use.At, refused.Use.Action, refused.Moved));
    }

    [Fact]
    public void ALocalBoundToAnAsyncBlocksTaskThatHoldsAGrantIsNeverAssignedOrExchangedAndItsDeclarationViewsIt()
    {
        var t = u.Local("t", u.Pending);
        var block = f.Signed(
            new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), u.Pending, isValueTask: false),
            NestedFragments.Needing(new Need(g, Holder.Frozen, AsLeaseArgument: true)));
        var bound = StatementUsesFragments.Declare(t, block);
        var again = Assign(UsesFragments.Ref(t), UsesFragments.Ref(u.Local("other", u.Pending)));
        var swapped = Swap(UsesFragments.Ref(t), UsesFragments.Ref(u.Local("spare", u.Pending)));
        var replaced = Replace(UsesFragments.Ref(t), UsesFragments.Ref(u.Local("fill", u.Pending)));
        var body = HandBuiltModel.Block(bound, StatementUsesFragments.Run(again), StatementUsesFragments.Run(swapped), StatementUsesFragments.Run(replaced));

        var viewed = f.At(bound, body, FlowStepKind.Declare)[^1].Uses;

        Assert.Equal([["!PendingTaskEscapes"]], f.Told(again, body));
        Assert.Equal([["spare:Exchange", "!PendingTaskEscapes"]], f.Told(swapped, body));
        Assert.Equal([["!PendingTaskEscapes"]], f.Told(replaced, body));
        Assert.Equal((new Place(t), UseAction.LiveView, t), (Assert.Single(viewed).Place, viewed[0].Action, viewed[0].Until));
    }

    [Fact]
    public void AStoreThatReplacesAHeldValueReadsWhatItsDropReadsFromContext()
    {
        var n = new NestedFragments();
        var c = u.Local("c", n.Conn);
        var read = new Installed(u.Gauge, Holder.Frozen);
        var stored = Assign(UsesFragments.Ref(c), UsesFragments.New(n.Conn, null, []));
        _ = f.Signed(n.Close, NestedFragments.Reading(u.Gauge, Holder.Frozen));
        f.Context.Add(read);

        var made = Assert.Single(f.At(stored));

        Assert.Equal([UseAction.Move, UseAction.Replace, UseAction.Freeze], made.Uses.Select(use => use.Action));
        Assert.Equal((new Place(read), UseRole.Installed), (made.Uses[^1].Place, made.Uses[^1].Role));
    }

    [Fact]
    public void ARefusedTupleTargetOnlyReadsItsValueSoNoNameOnEitherSideChanges()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Engine);
        var t = u.Local("t", pair);
        var swapped = Tuple(UsesFragments.Ref(b), UsesFragments.Ref(a));
        var literal = Assign(Tuple(UsesFragments.Ref(a), UsesFragments.Ref(b)), swapped);
        var named = Assign(Tuple(UsesFragments.Ref(a), UsesFragments.Ref(b)), UsesFragments.Ref(t));
        var made = Assign(Tuple(UsesFragments.Ref(a), UsesFragments.Ref(b)), UsesFragments.Call(u.Static("MakePair", pair), null));

        Assert.Equal([["b:Read", "a:Read", "+tmp"]], f.Told(swapped, literal));
        Assert.Equal([["tmp:Read"]], f.Told(literal));
        Assert.Equal([["t:Read"]], f.Told(named));
        Assert.True(WalkRefused(literal).IsClean);
        Assert.True(WalkRefused(named, StatementUsesFragments.Declare(t, Tuple(UsesFragments.New(u.F.Engine, null, []), UsesFragments.New(u.F.Engine, null, [])))).IsClean);
        Assert.True(WalkRefused(made).IsClean);
    }

    private StatementUsesFragments.Walked WalkRefused(AssignmentExpression refused, params Statement[] before)
    {
        return f.Walk(HandBuiltModel.Block(
        [
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Declare(b, UsesFragments.New(u.F.Engine, null, [])),
            .. before,
            StatementUsesFragments.Run(refused),
            StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink("frozen"), null, UsesFragments.Ref(a))),
            StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink("frozen"), null, UsesFragments.Ref(b))),
        ]));
    }

    [Fact]
    public void ACompoundAssignmentToACopyableTargetReadsItAtItsRunAndWritesItAtItsEvaluate()
    {
        var level = f.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef);
        var field = Compound(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V), f.One());
        var set = Compound(UsesFragments.Get(UsesFragments.Ref(g), level), f.One());

        Assert.Equal([["g.V:Read"]], f.Told(field, kind: FlowStepKind.Run));
        Assert.Equal([["g.V:Write"]], f.Told(field));
        Assert.Equal("Copy", f.Stood(field));
        Assert.Equal([["g:LiveView"]], f.Told(set, kind: FlowStepKind.Run));
        Assert.Equal([["g:Borrow"]], f.Told(set));
    }

    [Fact]
    public void ACompoundAssignmentToAnOwnedTargetCallsItsOperatorThenStoresAfterThatCallReturned()
    {
        var added = Compound(UsesFragments.Ref(a), UsesFragments.Ref(b), f.Plus(u.F.Engine, "borrowed", "frozen"));

        Assert.Empty(f.At(added, kind: FlowStepKind.Run));
        Assert.Equal([["a:Borrow", "b:Freeze", "+tmp"], ["tmp:Move", "a:Replace"], ["tmp:End"]], f.Told(added));
    }

    [Fact]
    public void ASwapExchangesEachLocationTogetherAndStandsAsNothing()
    {
        var owned = Swap(UsesFragments.Ref(a), OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner));
        var copies = Swap(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V), OwnedSlotFragments.Access(UsesFragments.Ref(u.Local("h", u.Gauge)), u.V));

        Assert.Equal([["a:Exchange", "g.Inner:Exchange"]], f.Told(owned));
        Assert.Equal([["g.V:Write", "h.V:Write"]], f.Told(copies));
        Assert.Equal("Nothing", f.Stood(owned));
    }

    [Fact]
    public void AReplaceMovesItsValueExchangesItsSlotAndYieldsTheOldValueAsATemporary()
    {
        var replaced = Replace(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner), UsesFragments.Ref(b));
        var filled = new DefaultExpression(HandBuiltModel.Node(), u.F.Engine);

        var made = Assert.Single(f.At(replaced));

        Assert.Equal(["b:Move", "g.Inner:Exchange", "+tmp"], StatementUsesFragments.Told(made));
        Assert.Equal(new Place(replaced), Assert.Single(made.Starts));
        Assert.Equal("Temporary tmp", f.Stood(replaced));
        Assert.Equal([["+tmp"]], f.Told(filled));
        Assert.Equal([["tmp:Move", "a:Exchange", "+tmp"]], f.Told(Replace(UsesFragments.Ref(a), filled)));
    }

    [Fact]
    public void ATakeExchangesItsSourceAndItsReceivingLocationIsStoredAsAnyAssignmentStoresIt()
    {
        var taken = Take(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner));
        var into = Assign(UsesFragments.Ref(a), taken);
        var declared = StatementUsesFragments.Declare(u.Local("top", u.F.Engine), Take(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner)));

        Assert.Equal([["g.Inner:Exchange", "+tmp"]], f.Told(taken, into));
        Assert.Equal([["tmp:Move", "a:Replace"]], f.Told(into));
        Assert.Equal([["tmp:Move", "+top"], ["tmp:End"]], f.Told(declared, kind: FlowStepKind.Declare));
    }

    [Fact]
    public void AnArgumentLentToTheCallThatMakesTheValueHasEndedWhenTheStoreIsJudged()
    {
        var make = UsesFragments.Call(u.Static("Make", u.F.Engine, UsesFragments.Taking("borrowed", u.F.Engine)), null, UsesFragments.Ref(a));
        var stored = f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Run(Assign(UsesFragments.Ref(a), make))));
        var lent = f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Declare(u.Local("r", u.F.Engine, Holder.ReadonlyRef), UsesFragments.Ref(a)),
            StatementUsesFragments.Run(Assign(UsesFragments.Ref(a), UsesFragments.New(u.F.Engine, null, [])))));

        var refused = Assert.Single(lent.Uses);

        Assert.True(stored.IsClean);
        Assert.Equal((UseAction.Replace, Holder.ReadonlyRef), (refused.Use.Action, refused.Lent?.Tier));
    }

    [Fact]
    public void ACompoundAssignmentWhoseOperatorTakesItsTargetLeavesTheTargetLiveAfterItsStore()
    {
        var look = UsesFragments.Call(f.S.Sink("frozen"), null, UsesFragments.Ref(a));
        var walked = f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Declare(b, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Run(Compound(UsesFragments.Ref(a), UsesFragments.Ref(b), f.Plus(u.F.Engine, "owned", "frozen"))),
            StatementUsesFragments.Run(look)));
        var twice = f.Walk(HandBuiltModel.Block(
            StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
            StatementUsesFragments.Run(Compound(UsesFragments.Ref(a), UsesFragments.Ref(a), f.Plus(u.F.Engine, "owned", "frozen")))));

        Assert.True(walked.IsClean);
        Assert.True(Assert.Single(twice.Uses).Beside.HasValue);
    }

    [Fact]
    public void AnExchangeNeedsEachLocationLiveAndUnlent()
    {
        Block swapping(params Statement[] before)
        {
            return HandBuiltModel.Block(
            [
                StatementUsesFragments.Declare(a, UsesFragments.New(u.F.Engine, null, [])),
                StatementUsesFragments.Declare(b, UsesFragments.New(u.F.Engine, null, [])),
                .. before,
                StatementUsesFragments.Run(Swap(UsesFragments.Ref(a), UsesFragments.Ref(b))),
            ]);
        }

        var lent = Assert.Single(f.Walk(swapping(StatementUsesFragments.Declare(u.Local("z", u.F.Engine, Holder.Frozen), UsesFragments.Ref(a)))).Uses);
        var moved = Assert.Single(f.Walk(swapping(StatementUsesFragments.Run(UsesFragments.Call(f.S.Sink(), null, UsesFragments.Ref(a))))).Uses);

        Assert.True(f.Walk(swapping()).IsClean);
        Assert.Equal((new Place(a), UseAction.Exchange, Holder.Frozen), (lent.Use.Place, lent.Use.Action, lent.Lent?.Tier));
        Assert.Equal((new Place(a), UseAction.Exchange, new Place(a)), (moved.Use.Place, moved.Use.Action, moved.Moved));
    }
}
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class UsesTableTupleStoreTests
{
    private readonly OwnedSlotFragments f = new();

    [Fact]
    public void AFieldThroughAnotherReceiverWritesThatReceiversPlace()
    {
        var other = Local("other", f.Engine);
        var field = Access(Ref(other), f.Rpm);
        var spare = Ref(Local("spare", f.Int32));
        var one = HandBuiltModel.Literal(f.Int32, 1L);
        var two = HandBuiltModel.Literal(f.Int32, 2L);
        var assignment = Assign(Pair(spare, field), Pair(two, one));
        var fieldStore = Assign(field, one);
        var spareStore = Assign(spare, two);
        var view = View(_ => Holder.Frozen, Signatures.Empty, assignment, fieldStore, spareStore);
        var plain = Uses(view, spareStore, fieldStore);

        Assert.Equal([(new Place(other).Field(f.Rpm), Holder.Frozen, UseAction.Write)], plain);
        Assert.Equal(plain, Uses(view, assignment));
    }

    [Fact]
    public void AnOrdinaryFieldRefusesAnOwnedElementWithoutChangingTheOwningStore()
    {
        var ordinary = Hold(f.Engine, "Shared", HandBuiltModel.Class("Ordinary"));
        var shared = new FieldReferenceExpression(HandBuiltModel.Node(), ordinary);
        var owner = Local("owner", f.Engine);
        var incoming = new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], null);
        var alsoOwned = Ref(Local("alsoOwned", f.Engine));
        var values = Pair(incoming, alsoOwned);
        var assignment = Assign(Pair(Ref(owner), shared), values);
        var plainOwner = Assign(Ref(owner), incoming);
        var plainShared = Assign(shared, alsoOwned);
        var view = View(_ => Holder.Owner, Signatures.Empty, assignment, plainOwner, plainShared);

        var plain = Uses(view, plainOwner, plainShared);
        var refusal = Assert.Single(Calls(view, plainShared).SelectMany(call => call.Refused));

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(alsoOwned, refusal.At);
        Assert.Same(ordinary, refusal.Subject);
        Assert.Contains((new Place(owner), Holder.Owner, UseAction.Replace), plain);
        Assert.Equal([new Place(incoming), new Place(alsoOwned.Local)], Uses(view, values).Select(use => use.Place));
        var projectedRefusal = Assert.Single(Calls(view, assignment).SelectMany(call => call.Refused));
        Assert.Equal((refusal.Reason, refusal.Subject), (projectedRefusal.Reason, projectedRefusal.Subject));
        Assert.Same(values, Assert.IsType<ElementReadExpression>(projectedRefusal.At).OwnershipSource);
        Assert.Contains((new Place(owner), Holder.Owner, UseAction.Replace), Uses(view, assignment));
    }

    [Fact]
    public void NestedTargetsStoreTheirCorrespondingElementsInOrder()
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Engine));
        var third = Ref(Local("third", f.Engine));
        var a = Ref(Local("a", f.Engine));
        var b = Ref(Local("b", f.Engine));
        var c = Ref(Local("c", f.Engine));
        var nested = Pair(a, b);
        var tuple = Pair(nested, c);
        var assignment = Assign(Pair(Pair(first, second), third), tuple);
        var plain = new[] { Assign(first, a), Assign(second, b), Assign(third, c) };
        var view = View(_ => Holder.Owner, Signatures.Empty, [assignment, .. plain]);

        Assert.Equal([new Place(a.Local), new Place(b.Local)], Uses(view, nested).Select(use => use.Place));
        Assert.Equal([new Place(nested), new Place(c.Local)], Uses(view, tuple).Select(use => use.Place));
        var stores = Uses(view, assignment);
        Assert.Equal((new Place(tuple), Holder.Owner, UseAction.Move), stores[0]);
        Assert.Equal(Uses(view, plain).Where(use => use.Action == UseAction.Replace), stores.Where(use => use.Action == UseAction.Replace));
    }

    [Fact]
    public void AConsumedTupleAssignmentRefusesEachSharedDestination()
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Engine));
        var value = Assign(Pair(first, second), Pair(Ref(Local("a", f.Engine)), Ref(Local("b", f.Engine))));
        var holder = HandBuiltModel.Class("Ordinary");
        var left = Hold(holder, "Left", holder);
        var right = Hold(holder, "Right", holder);
        var leftTarget = new FieldReferenceExpression(HandBuiltModel.Node(), left);
        var rightTarget = new FieldReferenceExpression(HandBuiltModel.Node(), right);
        var chained = Assign(Pair(leftTarget, rightTarget), value);
        var plain = new[] { Assign(leftTarget, first), Assign(rightTarget, second) };
        var view = View(_ => Holder.Owner, Signatures.Empty, [chained, .. plain]);
        var refused = Calls(view, chained).SelectMany(call => call.Refused).ToArray();

        Assert.Equal([(RowReason.Shared, left), (RowReason.Shared, right)], refused.Select(row => (row.Reason, row.Subject)));
        Assert.Equal(plain.SelectMany(store => Calls(view, store)).SelectMany(call => call.Refused).Select(row => (row.Reason, row.Subject)),
            refused.Select(row => (row.Reason, row.Subject)));
        Assert.All(refused, row => Assert.Same(value, Assert.IsType<ElementReadExpression>(row.At).OwnershipSource));
        Assert.Empty(Uses(view, chained));
    }

    [Fact]
    public void AConsumedNestedTupleAssignmentRefusesTransfersFromTheCorrespondingSlots()
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Engine));
        var spare = Ref(Local("spare", f.Int32));
        var value = Assign(Pair(first, Pair(spare, second)), Pair(Ref(Local("a", f.Engine)), Pair(HandBuiltModel.Literal(f.Int32, 1L), Ref(Local("b", f.Engine)))));
        var left = Ref(Local("left", f.Engine));
        var right = Ref(Local("right", f.Engine));
        var count = Ref(Local("count", f.Int32));
        var chained = Assign(Pair(left, Pair(count, right)), value);
        var view = View(_ => Holder.Owner, Signatures.Empty, chained);
        var moves = Calls(view, chained).SelectMany(call => call.Uses).Where(use => use.Action == UseAction.Move).ToArray();

        Assert.Equal([new Place(first.Local), new Place(second.Local)], moves.Select(use => Assert.IsType<SlotRead>(use.Place.Root).Source));
        Assert.All(moves, use =>
        {
            Assert.Equal(Holder.Frozen, use.Holder);
            Assert.Same(value, Assert.IsType<ElementReadExpression>(use.At).OwnershipSource);
        });
    }

    [Fact]
    public void ProjectingASelectedAssignmentResultUsesTheDestinationsAtThatPosition()
    {
        var a = Local("a", f.Engine);
        var b = Local("b", f.Engine);
        var c = Local("c", f.Engine);
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Engine));
        var left = Assign(Pair(Ref(a), Ref(b)), Pair(Ref(Local("p", f.Engine)), Ref(Local("q", f.Engine))));
        var right = Assign(Pair(Ref(c), Ref(b)), Pair(Ref(Local("r", f.Engine)), Ref(Local("s", f.Engine))));
        var one = HandBuiltModel.Literal(f.Int32, 1L);
        var test = new ComparisonPattern(HandBuiltModel.Node(), f.Int32, ComparisonKind.Equal, one);
        var fallback = new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null);
        var selected = new SwitchExpression(HandBuiltModel.Node(), Ref(Local("pick", f.Int32)),
        [
            new SwitchArm(HandBuiltModel.Node(), test, null, left),
            new SwitchArm(HandBuiltModel.Node(), fallback, null, right),
        ], left.Type);
        var assignment = Assign(Pair(first, second), selected);
        var view = View(_ => Holder.Owner, Signatures.Empty, assignment);
        var stores = Calls(view, assignment).SelectMany(call => call.Uses).ToArray();

        Assert.Equal(
            [(new Place(new SlotRead(new Place(a))), UseAction.Move), (new Place(new SlotRead(new Place(c))), UseAction.Move), (new Place(first.Local), UseAction.Replace),
                (new Place(new SlotRead(new Place(b))), UseAction.Move), (new Place(second.Local), UseAction.Replace)],
            stores.Select(use => (use.Place, use.Action)));
    }

    [Fact]
    public void AProjectedAssignmentResultLendsFromTheCorrespondingTarget()
    {
        var owner = Ref(Local("owner", f.Engine));
        var spare = Ref(Local("spare", f.Int32));
        var pair = Tuple(f.Int32, f.Engine);
        var targets = Literal(pair, spare, owner);
        var value = Assign(targets, Pair(HandBuiltModel.Literal(f.Int32, 1L), Ref(Local("incoming", f.Engine))));
        var element = Access(value, pair.PositionalFields[1]);
        var view = View(_ => Holder.Owner, Signatures.Empty, element);

        var read = UsesTable.Operand(element, view);

        Assert.Equal(StandsAs.Places, read.As);
        Assert.Equal(new Place(owner.Local), Assert.Single(read.Places));
        Assert.Equal(new Place(owner.Local), Assert.Single(read.ReadPlaces));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedCallResultGivesEachOwningTargetItsOwnTemporary(bool returnsFresh)
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Engine));
        var make = Static("MakePair", Tuple(f.Engine, f.Engine));
        var value = Call(make);
        var assignment = Assign(Pair(first, second), value);
        var a = new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], null);
        var b = new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], null);
        var plain = new[] { Assign(first, a), Assign(second, b) };
        var signatures = new Signatures(new Dictionary<object, MemberSignature>
        {
            [make] = MemberSignature.Nothing with { ReturnsFresh = returnsFresh },
        }, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var view = View(_ => Holder.Owner, signatures, [assignment, .. plain]);
        var stores = Uses(view, assignment);
        var transfers = stores.Skip(1).Where(use => use.Action != UseAction.End).ToArray();

        Assert.Equal(new Place(value), Assert.Single(Calls(view, value).SelectMany(call => call.Starts)));
        Assert.Equal((new Place(value), Holder.Owner, UseAction.Move), stores[0]);
        Assert.Equal(Uses(view, plain).Select(use => use.Action), transfers.Select(use => use.Action));
        Assert.Equal(Uses(view, plain).Where(use => use.Action == UseAction.Replace), transfers.Where(use => use.Action == UseAction.Replace));
        Assert.Equal(2, transfers.Where(use => use.Action == UseAction.Move).Select(use => use.Place).Distinct().Count());
    }

    [Fact]
    public void ALocalTupleUsesItsElementPlacesLikeExplicitMemberReads()
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Int32));
        var pair = Tuple(f.Engine, f.Int32);
        var local = Local("pair", pair);
        var value = Ref(local);
        var assignment = Assign(Pair(first, second), value);
        var readOwned = Access(Ref(local), pair.PositionalFields[0]);
        var readCopy = Access(Ref(local), pair.PositionalFields[1]);
        var firstStore = Assign(first, readOwned);
        var secondStore = Assign(second, readCopy);
        var view = View(_ => Holder.Owner, Signatures.Empty, assignment, firstStore, secondStore);
        var plain = Uses(view, readOwned, firstStore, readCopy, secondStore);

        Assert.Contains((new Place(local).Field(0), Holder.Owner, UseAction.Move), plain);
        Assert.Contains((new Place(local).Field(1), Holder.Owner, UseAction.Read), plain);
        Assert.False(OwnershipTable.HolderAllows(Holder.Owner, UseAction.Move, fieldsFollowed: 1));
        Assert.Equal(plain, Uses(view, assignment));
    }

    private BodyView View(Func<LocalVariable, Holder> tier, Signatures signatures, params object[] roots)
    {
        return new BodyView(tier, Holder.ReadonlyRef, BodyView.TakersOf(roots), signatures, f.Clones());
    }

    private static TupleLiteralExpression Pair(Expression first, Expression second)
    {
        return Literal(Tuple(first.Type, second.Type), first, second);
    }

    private static IEnumerable<Call> Calls(BodyView view, Expression expression)
    {
        return UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, expression), view);
    }

    private static (Place Place, Holder Holder, UseAction Action)[] Uses(BodyView view, params Expression[] expressions)
    {
        return expressions.SelectMany(expression => Calls(view, expression)).SelectMany(call => call.Uses)
            .Select(use => (use.Place, use.Holder, use.Action)).ToArray();
    }
}
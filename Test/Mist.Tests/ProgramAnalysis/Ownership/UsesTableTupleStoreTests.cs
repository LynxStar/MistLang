using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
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
    public void ALocalTupleTakesItsElementPlacesBeforeReplacingTargets()
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Int32));
        var pair = Tuple(f.Engine, f.Int32);
        var local = Local("pair", new NamedTupleType(pair, ["engine", "number"]));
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

        var takes = plain.Where(use => use.Place.Root == local);
        var stores = plain.Where(use => use.Place.Root != local);

        Assert.Equal([.. takes, .. stores], Uses(view, assignment));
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
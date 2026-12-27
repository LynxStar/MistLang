using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class UsesTableStoreAndTupleValueTests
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
        var fieldStore = Assign(field, one);
        var spareStore = Assign(spare, two);
        var view = View(_ => Holder.Frozen, Signatures.Empty, fieldStore, spareStore);
        var plain = Uses(view, spareStore, fieldStore);

        Assert.Equal([(new Place(other).Field(f.Rpm), Holder.Frozen, UseAction.Write)], plain);
    }

    [Fact]
    public void AnOrdinaryFieldRefusesAnOwnedValueWithoutChangingTheOwningStore()
    {
        var ordinary = Hold(f.Engine, "Shared", HandBuiltModel.Class("Ordinary"));
        var shared = new FieldReferenceExpression(HandBuiltModel.Node(), ordinary);
        var owner = Local("owner", f.Engine);
        var incoming = new NewExpression(HandBuiltModel.Node(), f.Engine, [], null, [], null);
        var alsoOwned = Ref(Local("alsoOwned", f.Engine));
        var values = Pair(incoming, alsoOwned);
        var plainOwner = Assign(Ref(owner), incoming);
        var plainShared = Assign(shared, alsoOwned);
        var view = View(_ => Holder.Owner, Signatures.Empty, values, plainOwner, plainShared);

        var plain = Uses(view, plainOwner, plainShared);
        var refusal = Assert.Single(Calls(view, plainShared).SelectMany(call => call.Refused));

        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Same(alsoOwned, refusal.At);
        Assert.Same(ordinary, refusal.Subject);
        Assert.Contains((new Place(owner), Holder.Owner, UseAction.Replace), plain);
        Assert.Equal([new Place(incoming), new Place(alsoOwned.Local)], Uses(view, values).Select(use => use.Place));
    }

    [Fact]
    public void NestedTupleValuesMoveTheirElementsInOrder()
    {
        var a = Ref(Local("a", f.Engine));
        var b = Ref(Local("b", f.Engine));
        var c = Ref(Local("c", f.Engine));
        var nested = Pair(a, b);
        var tuple = Pair(nested, c);
        var view = View(_ => Holder.Owner, Signatures.Empty, tuple);

        Assert.Equal([(new Place(a.Local), Holder.Owner, UseAction.Move), (new Place(b.Local), Holder.Owner, UseAction.Move)], Uses(view, nested));
        Assert.Equal([(new Place(nested), Holder.Owner, UseAction.Move), (new Place(c.Local), Holder.Owner, UseAction.Move)], Uses(view, tuple));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedTupleCallResultMovesIntoOneOwningSlot(bool returnsFresh)
    {
        var pair = Tuple(f.Engine, f.Engine);
        var target = Local("pair", pair);
        var make = Static("MakePair", pair);
        var value = Call(make);
        var assignment = Assign(Ref(target), value);
        var signatures = new Signatures(new Dictionary<object, MemberSignature>
        {
            [make] = MemberSignature.Nothing with { ReturnsFresh = returnsFresh },
        }, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());
        var view = View(_ => Holder.Owner, signatures, assignment);

        Assert.Equal(new Place(value), Assert.Single(Calls(view, value).SelectMany(call => call.Starts)));
        Assert.Equal([(new Place(value), Holder.Owner, UseAction.Move), (new Place(target), Holder.Owner, UseAction.Replace)], Uses(view, assignment));
    }

    [Fact]
    public void ALocalTupleExposesItsElementPlaces()
    {
        var first = Ref(Local("first", f.Engine));
        var second = Ref(Local("second", f.Int32));
        var pair = Tuple(f.Engine, f.Int32);
        var local = Local("pair", new NamedTupleType(pair, ["engine", "number"]));
        var readOwned = Access(Ref(local), pair.PositionalFields[0]);
        var readCopy = Access(Ref(local), pair.PositionalFields[1]);
        var firstStore = Assign(first, readOwned);
        var secondStore = Assign(second, readCopy);
        var view = View(_ => Holder.Owner, Signatures.Empty, firstStore, secondStore);
        var plain = Uses(view, readOwned, firstStore, readCopy, secondStore);

        Assert.Contains((new Place(local).Field(0), Holder.Owner, UseAction.Move), plain);
        Assert.Contains((new Place(local).Field(1), Holder.Owner, UseAction.Read), plain);
        Assert.False(OwnershipTable.HolderAllows(Holder.Owner, UseAction.Move, fieldsFollowed: 1));
    }

    private BodyView View(Func<LocalVariable, Holder> tier, Signatures signatures, params object[] roots)
    {
        return new BodyView(new FlowGraphs(), tier, Holder.ReadonlyRef, BodyView.TakersOf(roots), signatures, f.Clones());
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
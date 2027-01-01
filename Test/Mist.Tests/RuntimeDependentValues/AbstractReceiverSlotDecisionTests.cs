using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A member reached through a value held as an abstract's closing reads that value's own slot, as through a
/// class closing (runtime-dependent-values Requirements 7.6 and 11.2).
/// </summary>
[Trait("Tier", "1")]
public sealed class AbstractReceiverSlotDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly AbstractType take;
    private readonly TypeParameter own;
    private readonly MemberType taker;
    private readonly SlotCapture first;
    private readonly Value n;
    private readonly Value m;

    public AbstractReceiverSlotDecisionTests()
    {
        reading = new FactReading(graphs);
        take = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ITake<>", "Probe", new Scope(null), null, null), "N", slots.ZeroOrPositive);
        own = take.TypeParametersList[0];
        taker = HandBuiltSlots.Generic(HandBuiltModel.Class("Taker<>"), "N", slots.ZeroOrPositive);
        ((ClassType)taker).BaseAbstractTypes.Add(slots.Closed(take, taker.TypeParametersList[0]));
        first = slots.Capture(new LocalVariable("n", slots.Int));
        n = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
        m = graphs.FactValues.Create(slots.Int, "m", HandBuiltModel.Node());
    }

    private IMistType Unknown => slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);

    private RefinementArgument Range => new(slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), null);

    private static FactState Evaluated(FactState state, Expression receiver, Value held)
    {
        return state with { Results = ImmutableDictionary<object, Term>.Empty.SetItem(receiver, new Term(held)) };
    }

    private static MemberHolder Holder(Value held, TypeParameter slot, ConstructedType closing)
    {
        return new MemberHolder(held, new AbstractSlot(slot, closing.FullyQualifiedName));
    }

    [Fact]
    public void TheBinderGivesAReceiverHeldAsAnAbstractsRefinementClosingACaptureOfItsOwnSlot()
    {
        var closing = slots.Closed(take, Range);
        var receiver = HandBuiltRefinements.Local(closing, "t");

        var (owned, captures) = ReceiverSlots.Own(receiver, closing, slots.Refinements.Built.Interner);

        var capture = Assert.Single(captures);
        var read = Assert.IsType<MemberAccessExpression>(capture.Initializer);
        Assert.Same(receiver, read.Receiver);
        Assert.Same(own, Assert.IsType<TypeResult>(read.Member).Type);
        Assert.Same(capture, Assert.IsType<CapturedValue>(Assert.Single(owned!.TypeArguments)).Capture);
    }

    [Fact]
    public void AnAbstractsRefinementSlotIsTheReceiversOwnAtTheSiteThatMeetsIt()
    {
        var range = Range;
        var receiver = HandBuiltRefinements.Local(slots.Closed(take, range), "t");

        Assert.Same(own, new SlotMeeting([], Receiver: receiver).ReceiverSlot(range));
    }

    [Fact]
    public void AnAbstractClosedWithUnknownMarksTheSlotItsMemberNamesAsTheReceiversOwn()
    {
        var receiver = HandBuiltRefinements.Local(slots.Closed(take, UnknownType.Instance), "t");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

        var marked = Assert.IsType<ConstructedType>(OwnSlots.Mark(receiver, slots.ArrayOf(own), slots.ArrayOf(Unknown), owned));

        var capture = Assert.IsType<CapturedValue>(marked.TypeArguments[1]).Capture;
        Assert.Same(receiver, Assert.IsType<MemberAccessExpression>(capture.Initializer).Receiver);
        Assert.Same(own, Assert.Single(owned).Value);
    }

    [Fact]
    public void TheReceiversOwnSlotThroughAnAbstractIsReadFromTheHolderOfTheClosingItHolds()
    {
        var closing = slots.Closed(take, UnknownType.Instance);
        var t = new LocalVariable("t", closing);
        var receiver = HandBuiltRefinements.Read(t);
        var held = graphs.FactValues.Create(closing, "t", HandBuiltModel.Node());
        var state = Evaluated(FactState.Empty with { Bindings = Bindings.Empty.Set(first, n).Set(t, held).Set(Holder(held, own, closing), m) }, receiver, held);
        var meeting = new SlotMeeting([first], Receiver: receiver) { Declared = slots.ArrayOf(own) };

        var unproven = SlotIdentity.Judge(state, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting);
        var proven = SlotIdentity.Judge(state with { Bindings = state.Bindings.Set(Holder(held, own, closing), n) }, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting);

        Assert.Equal(("n", "t.N"), (unproven?.Left, unproven?.Right));
        Assert.Null(proven);
    }

    [Fact]
    public void AValueHeldAsAnAbstractsClosingKeepsTheSlotItsObjectWasCreatedWith()
    {
        var x = slots.Capture(new LocalVariable("x", slots.Int));
        var created = new NewExpression(HandBuiltModel.Node(), slots.Closed(taker, x.Value), [], null, [], null);
        var target = slots.Closed(take, x.Value);
        var made = graphs.FactValues.Create(created.Type, "new Taker<x>()", HandBuiltModel.Node());
        var held = graphs.FactValues.Create(target, "t", HandBuiltModel.Node());
        var state = FactState.Empty with { Bindings = Bindings.Empty.Set(new MemberHolder(made, taker.TypeParametersList[0]), n) };

        Assert.Same(n, SlotReads.Carry(state, made, held, created, target).Bindings.Get(Holder(held, own, target)));
        Assert.Null(SlotReads.Carry(FactState.Empty, made, held, created, target).Bindings.Get(Holder(held, own, target)));
    }

    [Fact]
    public void AResultReachedThroughAnAbstractHoldsTheReceiversOwnSlot()
    {
        var closing = slots.Closed(take, UnknownType.Instance);
        var items = new Property("Items", slots.ArrayOf(own), new MemberModifiers()) { DeclaringType = take };
        var receiver = HandBuiltRefinements.Local(closing, "t");
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), receiver, items.Name, slots.ArrayOf(Unknown), member: new PropertyResult(items, take, []));
        var owner = graphs.FactValues.Create(closing, "t", HandBuiltModel.Node());
        var made = graphs.FactValues.Create(reached.Type, "t.Items", HandBuiltModel.Node());
        var state = FactState.Empty with { Bindings = Bindings.Empty.Set(Holder(owner, own, closing), m) };
        var length = slots.Array.TypeParametersList[1];

        Assert.Same(m, SlotReads.Created(Evaluated(state, receiver, owner), reached, new Term(made), reading).Bindings.Get(new MemberHolder(made, length)));
        Assert.Null(SlotReads.Created(state, reached, new Term(made), reading).Bindings.Get(new MemberHolder(made, length)));
    }
}
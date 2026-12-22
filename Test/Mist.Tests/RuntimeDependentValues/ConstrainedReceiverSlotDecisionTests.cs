using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A member reached through a value typed by a type parameter reads that value's own slot through the constraint
/// the member is found through, as through that closing directly (runtime-dependent-values Requirement 7.6):
/// the meeting's own slot for a refinement closing, the mark for an <c>unknown</c> one, and the holder and
/// argument a read of the slot through the value is keyed by.
/// </summary>
[Trait("Tier", "1")]
public sealed class ConstrainedReceiverSlotDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FactReading reading = new(new LiftedReturns());
    private readonly AbstractType take;
    private readonly TypeParameter own;
    private readonly AbstractType more;
    private readonly AbstractType other;
    private readonly MemberType taker;
    private readonly SlotCapture first;
    private readonly Value n;
    private readonly Value m;

    public ConstrainedReceiverSlotDecisionTests()
    {
        take = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ITake<>", "Probe", new Scope(null), null, null), "N", slots.ZeroOrPositive);
        own = take.TypeParametersList[0];
        more = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IMore<>", "Probe", new Scope(null), null, null), "M", slots.ZeroOrPositive);
        more.BaseAbstractTypes.Add(slots.Closed(take, more.TypeParametersList[0]));
        other = (AbstractType)HandBuiltSlots.Generic(new AbstractType("IOther<>", "Probe", new Scope(null), null, null), "K", slots.ZeroOrPositive);
        taker = HandBuiltSlots.Generic(HandBuiltModel.Class("Taker<>"), "N", slots.ZeroOrPositive);
        ((ClassType)taker).BaseAbstractTypes.Add(slots.Closed(take, taker.TypeParametersList[0]));
        first = slots.Capture(new LocalVariable("n", slots.Int));
        n = new Value(slots.Int, "n", HandBuiltModel.Node());
        m = new Value(slots.Int, "m", HandBuiltModel.Node());
    }

    private IMistType Unknown => slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);

    private RefinementArgument Range => new(slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), null);

    private static TypeParameter Constrained(params IMistType[] constraints)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(constraints.Select(constraint => new TypeConstraint(constraint)));
        return parameter;
    }

    private static FactState Evaluated(FactState state, Expression receiver, Value held)
    {
        return state with { Results = ImmutableDictionary<object, Term>.Empty.SetItem(receiver, new Term(held)) };
    }

    private TypeInterner Interner => slots.Refinements.Built.Interner;

    [Fact]
    public void TheBinderGivesTheConstraintAtTheHeadOfAMembersPathACaptureOfTheReceiversOwnSlot()
    {
        var head = slots.Closed(more, Range);
        var inherited = slots.Closed(take, more.TypeParametersList[0]);
        var receiver = HandBuiltRefinements.Local(Constrained(head), "t");

        var (path, captures) = ReceiverSlots.Own(receiver, [head, inherited], Interner);

        var capture = Assert.Single(captures);
        Assert.Same(capture, Assert.IsType<CapturedValue>(Assert.Single(path[0].TypeArguments)).Capture);
        Assert.Same(inherited, path[1]);
        var read = Assert.IsType<MemberAccessExpression>(capture.Initializer);
        Assert.Same(receiver, read.Receiver);
        var member = Assert.IsType<TypeResult>(read.Member);
        Assert.Same(more.TypeParametersList[0], member.Type);
        Assert.Same(head, Assert.Single(member.BaseConstructions!));
    }

    [Fact]
    public void MethodsReachedThroughOneConstraintShareItsOwnedClosing()
    {
        var head = slots.Closed(take, Range);
        var receiver = HandBuiltRefinements.Local(Constrained(head), "t");
        var (first, second) = (new Method("Take", slots.Int, [], new MemberModifiers()), new Method("Make", slots.Int, [], new MemberModifiers()));
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [first] = [head], [second] = [head] };

        var (owned, captures) = ReceiverSlots.Own(receiver, paths, Interner);

        _ = Assert.Single(captures);
        Assert.Same(owned![first][0], owned[second][0]);
        Assert.NotSame(head, owned[first][0]);
    }

    [Fact]
    public void AReceiverTypedByItsClosingOrUnknownConstraintKeepsTheMembersPath()
    {
        var head = slots.Closed(take, UnknownType.Instance);
        IReadOnlyList<ConstructedType> path = [head];

        Assert.Same(path, ReceiverSlots.Own(HandBuiltRefinements.Local(slots.Closed(taker, Range), "t"), path, Interner).Path);
        Assert.Same(path, ReceiverSlots.Own(HandBuiltRefinements.Local(Constrained(head), "t"), path, Interner).Path);
    }

    [Fact]
    public void AnIndexerFoundThroughAConstraintIsReachedThroughThatConstraintOwned()
    {
        var indexer = new Indexer(slots.ArrayOf(own), [], new MemberModifiers()) { DeclaringType = take };
        take.IndexersList.Add(indexer);
        var range = Range;
        var receiver = HandBuiltRefinements.Local(Constrained(slots.Closed(other, Range), slots.Closed(take, range)), "t");

        var (owned, captures) = ReceiverSlots.Own(receiver, indexer, Interner);

        Assert.Same(take, owned!.Definition);
        Assert.Same(Assert.Single(captures), Assert.IsType<CapturedValue>(Assert.Single(owned.TypeArguments)).Capture);
    }

    [Fact]
    public void ARefinementSlotOfTheAbstractConstraintAReceiverIsTypedByIsTheReceiversOwn()
    {
        var range = Range;
        var receiver = HandBuiltRefinements.Local(Constrained(slots.Closed(take, range)), "t");

        Assert.Same(own, new SlotMeeting([], Receiver: receiver).ReceiverSlot(range));
    }

    [Fact]
    public void ARefinementSlotOfTheClassConstraintAReceiverIsTypedByIsTheReceiversOwn()
    {
        var range = Range;
        var receiver = HandBuiltRefinements.Local(Constrained(slots.Closed(taker, range)), "t");

        Assert.Same(taker.TypeParametersList[0], new SlotMeeting([], Receiver: receiver).ReceiverSlot(range));
    }

    [Fact]
    public void EachOfSeveralConstraintsOwnsTheSlotItClosesAndNoOther()
    {
        var (theirs, mine) = (Range, Range);
        var receiver = HandBuiltRefinements.Local(Constrained(slots.Closed(other, theirs), slots.Closed(take, mine)), "t");
        var meeting = new SlotMeeting([], Receiver: receiver);

        Assert.Same(other.TypeParametersList[0], meeting.ReceiverSlot(theirs));
        Assert.Same(own, meeting.ReceiverSlot(mine));
        Assert.Null(meeting.ReceiverSlot(Range));
    }

    [Fact]
    public void AReceiverTypedByAnUnconstrainedTypeParameterOwnsNoSlot()
    {
        var range = Range;
        var receiver = HandBuiltRefinements.Local(Constrained(), "t");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);
        var closed = slots.ArrayOf(Unknown);

        Assert.Null(new SlotMeeting([], Receiver: receiver).ReceiverSlot(range));
        Assert.Same(closed, OwnSlots.Mark(receiver, slots.ArrayOf(own), closed, owned));
        Assert.Empty(owned);
    }

    [Fact]
    public void AConstraintClosedWithUnknownMarksTheSlotItsMemberNamesAsTheReceiversOwn()
    {
        var receiver = HandBuiltRefinements.Local(Constrained(slots.Closed(take, UnknownType.Instance)), "t");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

        var marked = Assert.IsType<ConstructedType>(OwnSlots.Mark(receiver, slots.ArrayOf(own), slots.ArrayOf(Unknown), owned));

        var capture = Assert.IsType<CapturedValue>(marked.TypeArguments[1]).Capture;
        Assert.Same(receiver, Assert.IsType<MemberAccessExpression>(capture.Initializer).Receiver);
        Assert.Same(own, Assert.Single(owned).Value);
    }

    [Fact]
    public void AMemberInheritedThroughTheConstraintsBaseMarksTheConstraintsOwnSlot()
    {
        var receiver = HandBuiltRefinements.Local(Constrained(slots.Closed(more, UnknownType.Instance)), "t");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

        _ = OwnSlots.Mark(receiver, slots.ArrayOf(own), slots.ArrayOf(Unknown), owned);

        Assert.Same(more.TypeParametersList[0], Assert.Single(owned).Value);
    }

    [Fact]
    public void ASlotReadThroughTheReceiverIsKeyedAndClosedByTheConstraintItHolds()
    {
        var closing = slots.Closed(take, slots.Literal(20));
        var read = SlotReads.Read(HandBuiltRefinements.Local(Constrained(closing), "t"), own);

        Assert.Equal(new AbstractSlot(own, closing.FullyQualifiedName), SlotReads.Member(read));
        Assert.Same(closing.TypeArguments[0], SlotReads.Argument(read, own));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReclosedConstraintReusesOnlyTheReadOfItsOwnReceiver(bool sameReceiver)
    {
        var closing = slots.Closed(take, Range);
        var constrained = Constrained(closing);
        var original = HandBuiltRefinements.Local(constrained, "t");
        var receiver = sameReceiver ? original : HandBuiltRefinements.Local(constrained, "other");
        var read = new MemberAccessExpression(original.Node, original, own.Name, slots.Int, member: new TypeResult(own, [closing]));
        var capture = new SlotCapture("t.N", slots.Int, slots.Int, read, 0);
        var reclosed = slots.Closed(take, capture.Value);

        var actual = SlotReads.Read(receiver, own, reclosed);

        Assert.Same(receiver, actual.Receiver);
        Assert.Equal(sameReceiver, ReferenceEquals(read, actual));
    }

    [Fact]
    public void AValueTypedByATypeParameterHasSlotsWhereAConstraintDoes()
    {
        Assert.True(SlotReads.HasSlots(Constrained(slots.Closed(other, Range))));
        Assert.True(SlotReads.HasSlots(Constrained(Constrained(slots.Closed(take, Range)))));
        Assert.False(SlotReads.HasSlots(Constrained()));
    }

    [Fact]
    public void TheReceiversOwnSlotThroughAConstraintIsReadFromTheHolderOfTheClosingItHolds()
    {
        var closing = slots.Closed(take, UnknownType.Instance);
        var t = new LocalVariable("t", Constrained(closing));
        var receiver = HandBuiltRefinements.Read(t);
        var held = new Value(t.Type, "t", HandBuiltModel.Node());
        var holder = new MemberHolder(held, new AbstractSlot(own, closing.FullyQualifiedName));
        var state = Evaluated(FactState.Empty with { Bindings = Bindings.Empty.Set(first, n).Set(t, held).Set(holder, m) }, receiver, held);
        var meeting = new SlotMeeting([first], Receiver: receiver) { Declared = slots.ArrayOf(own) };

        var unproven = SlotIdentity.Judge(state, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting);
        var proven = SlotIdentity.Judge(state with { Bindings = state.Bindings.Set(holder, n) }, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting);

        Assert.Equal(("n", "t.N"), (unproven?.Left, unproven?.Right));
        Assert.Null(proven);
    }

    [Fact]
    public void AnArgumentMustMeetTheSlotOfTheSelectedClosingOfTheSameAbstract()
    {
        var ordinary = new TypeParameter("A", 1, take.Scope, take);
        take.TypeParametersList.Add(ordinary);
        var numeric = slots.Closed(take, Unknown, slots.Int);
        var text = slots.Closed(take, Unknown, slots.Refinements.String);
        var t = new LocalVariable("t", Constrained(numeric, text));
        var receiver = HandBuiltRefinements.Read(t);
        var held = new Value(t.Type, "t", HandBuiltModel.Node());
        var firstSlot = new MemberHolder(held, new AbstractSlot(own, numeric.FullyQualifiedName));
        var secondSlot = new MemberHolder(held, new AbstractSlot(own, text.FullyQualifiedName));
        var state = Evaluated(FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(first, n).Set(t, held).Set(firstSlot, n).Set(secondSlot, m),
        }, receiver, held);
        var meeting = new SlotMeeting([first], Receiver: receiver) { Declared = slots.ArrayOf(own) };

        Assert.Null(SlotIdentity.Judge(state, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting with { Path = [numeric] }));
        Assert.NotNull(SlotIdentity.Judge(state, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting with { Path = [text] }));
    }

    [Fact]
    public void ARefinementSlotOfTheConstraintIsMetByTheReceiversOwnRead()
    {
        var range = Range;
        var closing = slots.Closed(take, range);
        var t = new LocalVariable("t", Constrained(closing));
        var receiver = HandBuiltRefinements.Read(t);
        var held = new Value(t.Type, "t", HandBuiltModel.Node());
        var holder = new MemberHolder(held, new AbstractSlot(own, closing.FullyQualifiedName));
        var state = Evaluated(FactState.Empty with { Bindings = Bindings.Empty.Set(first, n).Set(t, held).Set(holder, m) }, receiver, held);
        var meeting = new SlotMeeting([first], Receiver: receiver);

        var unproven = SlotIdentity.Judge(state, slots.Create(first), slots.ArrayOf(range), reading, meeting: meeting);
        var proven = SlotIdentity.Judge(state with { Bindings = state.Bindings.Set(holder, n) }, slots.Create(first), slots.ArrayOf(range), reading, meeting: meeting);

        Assert.Equal(("n", "t.N"), (unproven?.Left, unproven?.Right));
        Assert.Null(proven);
    }
}
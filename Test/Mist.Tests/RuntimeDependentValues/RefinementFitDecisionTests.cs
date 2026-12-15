using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The fit judgement of runtime-dependent-values Requirement 2 over a hand-built state, for each kind of
/// target slot: what is provable about the source's slot, read through the value's own holder, must lie
/// inside the target's refinement, or equal the one value a literal, a dependent parameter or an exact
/// capture stands for.
/// </summary>
[Trait("Tier", "1")]
public sealed class RefinementFitDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FactReading reading = new(new LiftedReturns());
    private readonly MemberType ring;
    private readonly TypeParameter capacity;
    private readonly RefinedType range;
    private readonly LocalVariable n;
    private readonly SlotCapture written;
    private readonly LocalVariable some;
    private readonly Value held;
    private readonly Value read;

    public RefinementFitDecisionTests()
    {
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
        n = new LocalVariable("n", range);
        written = slots.Capture(n, slots.Int);
        some = new LocalVariable("ring", slots.Closed(ring, UnknownType.Instance));
        held = new Value(some.Type, "ring", HandBuiltModel.Node());
        read = new Value(slots.Int, "ring.Capacity", HandBuiltModel.Node());
    }

    private FactState Holding(params Fact[] facts)
    {
        var state = FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(some, held).Set(new MemberHolder(held, capacity), read),
            Kept = ImmutableDictionary<SlotCapture, IntegralSet>.Empty.Add(written, Between(11, 29)),
        };

        return state with { Bag = facts.Aggregate(state.Bag, (bag, fact) => bag.Add(fact)) };
    }

    private static IntegralSet Between(long low, long high)
    {
        return new IntegralSet([new IntegralInterval(low, high)]);
    }

    private Fact Within(long low, long high)
    {
        return Fact.In(read, Between(low, high));
    }

    private UnprovenSlot? Judge(FactState state, IMistType target, SlotMeeting? meeting = null)
    {
        return SlotIdentity.Judge(state, HandBuiltRefinements.Read(some), target, reading, meeting: meeting);
    }

    private static string? Case(UnprovenSlot? unproven)
    {
        return unproven?.Proof is Refuted refuted ? FailingCase.Describe(refuted) : null;
    }

    [Fact]
    public void ALiteralTargetNeedsTheReadToBeThatValue()
    {
        Assert.Null(Judge(Holding(new Fact(new Term(read).Subtract(new Term(15)), Relation.Equal)), slots.Closed(ring, slots.Literal(15))));

        var unproven = Judge(Holding(Within(11, 29)), slots.Closed(ring, slots.Literal(15)));

        Assert.Null(unproven?.Refinement);
        Assert.Equal(("ring.Capacity", "15"), (unproven?.Left, unproven?.Right));
        Assert.NotNull(Case(unproven));
    }

    [Fact]
    public void ACaptureTargetAdmitsEveryReadInsideTheRefinementItKept()
    {
        Assert.Null(Judge(Holding(Within(12, 20)), slots.Closed(ring, written.Value)));

        var unproven = Judge(Holding(Within(11, 40)), slots.Closed(ring, written.Value));

        Assert.Equal("int >= 11 and <= 29", unproven?.Refinement);
        Assert.StartsWith("fails when ring.Capacity >= 30", Case(unproven), StringComparison.Ordinal);
    }

    [Fact]
    public void ARefinementArgumentTargetAdmitsEveryReadItsPredicateAdmits()
    {
        var target = slots.Closed(ring, slots.Refinements.Built.Interner.GetOrCreateRefinement(slots.Int, range, null));

        Assert.Null(Judge(Holding(Within(11, 29)), target));

        var unproven = Judge(Holding(), target);

        Assert.Equal("int >= 11 and <= 29", unproven?.Refinement);
        Assert.NotNull(Case(unproven));
    }

    [Fact]
    public void AnUnknownTargetOwesNothingWhereACaptureTargetRefusesTheSameRead()
    {
        Assert.Null(Judge(Holding(), slots.Closed(ring, UnknownType.Instance)));
        Assert.NotNull(Judge(Holding(), slots.Closed(ring, written.Value)));
    }

    [Fact]
    public void ADeclarationsDependentParameterIsMetByEqualityNotByItsDomain()
    {
        var parameter = slots.Dependent("N");
        var bound = new Value(slots.Int, "N", HandBuiltModel.Node());
        var state = Holding(Within(11, 29)) with { Bindings = Holding().Bindings.Set(parameter, bound) };

        Assert.Null(Judge(state with { Bag = state.Bag.Add(new Fact(new Term(read).Subtract(new Term(bound)), Relation.Equal)) }, slots.Closed(ring, parameter)));

        var unproven = Judge(state, slots.Closed(ring, parameter));

        Assert.Null(unproven?.Refinement);
        Assert.Equal(("ring.Capacity", "N"), (unproven?.Left, unproven?.Right));
    }

    [Fact]
    public void AnExactCaptureIsMetByEqualityWithItsValueWhereARefinementWouldAdmit()
    {
        var value = new Value(slots.Int, "n", HandBuiltModel.Node());
        var state = Holding(Within(11, 29)) with { Bindings = Holding().Bindings.Set(written, value) };

        Assert.Null(Judge(state, slots.Closed(ring, written.Value)));
        Assert.NotNull(Judge(state, slots.Closed(ring, written.Value), new SlotMeeting([written])));
        Assert.Null(Judge(
            state with { Bag = state.Bag.Add(new Fact(new Term(read).Subtract(new Term(value)), Relation.Equal)) },
            slots.Closed(ring, written.Value), new SlotMeeting([written])));
    }

    [Fact]
    public void ARefSiteMeetsAnExactCaptureByRefinementEqualityAndByItsValue()
    {
        var value = new Value(slots.Int, "n", HandBuiltModel.Node());
        var argument = slots.Capture(n, slots.Int);
        var narrower = slots.Capture(n, slots.Int);
        var state = Holding(Within(11, 29)) with
        {
            Bindings = Holding().Bindings.Set(written, value),
            Kept = Holding().Kept.Add(argument, Between(11, 29)).Add(narrower, Between(11, 19)),
        };
        var equal = state with { Bag = state.Bag.Add(new Fact(new Term(read).Subtract(new Term(value)), Relation.Equal)) };
        var exact = SlotMeeting.Equal with { Exact = [written] };

        UnprovenSlot? judge(FactState at, SlotCapture closing, SlotMeeting meeting)
        {
            var local = new LocalVariable("other", slots.Closed(ring, closing.Value));
            var bound = at with { Bindings = at.Bindings.Set(local, held) };
            return SlotIdentity.Judge(bound, HandBuiltRefinements.Read(local), slots.Closed(ring, written.Value), reading, meeting: meeting);
        }

        Assert.Null(judge(state, argument, SlotMeeting.Equal));
        Assert.NotNull(judge(state, argument, exact));
        Assert.Null(judge(equal, argument, exact));
        Assert.NotNull(judge(equal, narrower, exact));
    }

    [Fact]
    public void ASlotTheReceiversTypeClosesIsMetByEqualityWithTheReadThroughTheReceiver()
    {
        var q = new LocalVariable("q", slots.Closed(ring, written.Value));
        var owner = new Value(q.Type, "q", HandBuiltModel.Node());
        var own = new Value(slots.Int, "q.Capacity", HandBuiltModel.Node());
        var state = Holding(Within(12, 20)) with { Bindings = Holding().Bindings.Set(q, owner).Set(new MemberHolder(owner, capacity), own) };
        var through = new SlotMeeting([], Receiver: HandBuiltRefinements.Read(q));
        var target = slots.Closed(ring, written.Value);

        Assert.Null(Judge(state, target));

        var unproven = Judge(state, target, through);

        Assert.Equal(("ring.Capacity", "q.Capacity"), (unproven?.Left, unproven?.Right));
        Assert.Null(Judge(state with { Bag = state.Bag.Add(new Fact(new Term(read).Subtract(new Term(own)), Relation.Equal)) }, target, through));

        var same = new LocalVariable("same", target);
        Assert.NotNull(SlotIdentity.Judge(state with { Bindings = state.Bindings.Set(same, held) }, HandBuiltRefinements.Read(same), target, reading, meeting: through));
    }

    [Fact]
    public void ANestedPairIsMetByRefinementEquality()
    {
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var other = slots.Capture(n, slots.Int);
        var narrower = slots.Capture(n, slots.Int);
        var state = Holding() with { Kept = Holding().Kept.Add(other, Between(11, 29)).Add(narrower, Between(11, 19)) };
        var source = slots.Closed(list, slots.Closed(ring, written.Value));

        Assert.Null(SlotIdentity.Judge(state, source, slots.Closed(list, slots.Closed(ring, other.Value)), through: null, reading));
        Assert.NotNull(SlotIdentity.Judge(state, source, slots.Closed(list, slots.Closed(ring, narrower.Value)), through: null, reading));
        Assert.NotNull(SlotIdentity.Judge(state, source, slots.Closed(list, slots.Closed(ring, slots.Literal(15))), through: null, reading));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArrayElementClosingFitsOnlyAnEqualRefinement(bool capture)
    {
        var state = Holding();
        var targetSlot = new RefinementArgument(slots.Int, range, null);
        var source = slots.Closed(slots.Array, slots.Closed(ring, capture ? written.Value : slots.Literal(15)), slots.Literal(1));
        var target = slots.Closed(slots.Array, slots.Closed(ring, targetSlot), slots.Literal(1));

        var fit = SlotIdentity.Judge(state, source, target, through: null, reading);
        var reverse = SlotIdentity.Judge(state, target, source, through: null, reading);

        Assert.Equal(capture, fit is null);
        Assert.Equal(capture, reverse is null);
    }

    [Fact]
    public void ANestedPairMeetsAnExactCaptureByItsValueWhereACallsOwnCaptureStandsForOneValue()
    {
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var stated = slots.Capture(n, slots.Int);
        var mine = slots.Capture(n, slots.Int);
        var value = new Value(slots.Int, "m", HandBuiltModel.Node());
        var state = Holding() with
        {
            Bindings = Holding().Bindings.Set(stated, value).Set(mine, value),
            Kept = Holding().Kept.Add(stated, Between(11, 29)).Add(mine, Between(11, 29)),
        };
        var exact = new SlotMeeting([stated]);
        var values = exact with { Values = new HashSet<SlotCapture>(ReferenceEqualityComparer.Instance) { stated, mine } };

        UnprovenSlot? judge(SlotCapture source, SlotCapture target, SlotMeeting meeting, FactState? at = null)
        {
            return SlotIdentity.Judge(at ?? state, slots.Closed(list, slots.Closed(ring, source.Value)), slots.Closed(list, slots.Closed(ring, target.Value)), through: null, reading, meeting: meeting);
        }

        Assert.Null(judge(written, stated, SlotMeeting.Fit));
        Assert.NotNull(judge(written, stated, exact));
        Assert.Null(judge(written, stated, exact with { Inner = [stated] }));
        Assert.NotNull(judge(mine, stated, exact));
        Assert.Null(judge(mine, stated, values));
        Assert.NotNull(judge(mine, stated, values, state with { Bindings = state.Bindings.Set(mine, new Value(slots.Int, "k", HandBuiltModel.Node())) }));
        Assert.Null(judge(mine, written, SlotMeeting.Fit));
        Assert.NotNull(judge(mine, written, SlotMeeting.Fit with { Values = values.Values }));
    }
}
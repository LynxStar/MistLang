using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class SlotIdentityDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly MemberType ring;
    private readonly TypeParameter capacity;
    private readonly SlotCapture first;
    private readonly SlotCapture second;
    private readonly Value n;
    private readonly Value m;

    public SlotIdentityDecisionTests()
    {
        reading = new FactReading(graphs);
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        first = slots.Capture(new LocalVariable("n", slots.Int));
        second = slots.Capture(new LocalVariable("m", slots.Int));
        n = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
        m = graphs.FactValues.Create(slots.Int, "m", HandBuiltModel.Node());
    }

    private FactState Bound()
    {
        return FactState.Empty with { Bindings = Bindings.Empty.Set(first, n).Set(second, m) };
    }

    private FactState Keeping(FactState state, long low, long high, long otherLow, long otherHigh)
    {
        return state with
        {
            Kept = state.Kept.SetItem(first, new IntegralSet([new IntegralInterval(low, high)])).SetItem(second, new IntegralSet([new IntegralInterval(otherLow, otherHigh)])),
        };
    }

    private static FactState Knowing(FactState state, Fact fact)
    {
        return state with { Bag = state.Bag.Add(fact) };
    }

    private static Fact Equal(Term left, Term right)
    {
        return new Fact(left.Subtract(right), Relation.Equal);
    }

    private static UnprovenSlot? Unflowed(IMistType source, IMistType target)
    {
        return SlotIdentity.Judge(FactState.Empty, HandBuiltRefinements.Local(source, "ring"), target);
    }

    private UnprovenSlot? Judge(FactState state, IMistType source, IMistType target)
    {
        return SlotIdentity.Judge(state, HandBuiltRefinements.Local(source, "ring"), target, reading);
    }

    private static string? Case(UnprovenSlot? unproven)
    {
        return unproven?.Proof is Refuted refuted ? FailingCase.Describe(refuted) : null;
    }

    [Fact]
    public void WithNoFactsOnlyTheSameCaptureIsOneValue()
    {
        Assert.Null(Unflowed(slots.Closed(ring, first.Value), slots.Closed(ring, first.Value)));
        Assert.Null(Unflowed(slots.Closed(ring, slots.Literal(3)), slots.Closed(ring, slots.Literal(3))));

        var unproven = Unflowed(slots.Closed(ring, first.Value), slots.Closed(ring, second.Value));

        Assert.Equal(("n", "m"), (unproven?.Left, unproven?.Right));
        Assert.Null(unproven?.Proof);
    }

    [Fact]
    public void TwoCapturesFitWhereTheSourcesKeptRefinementLiesInsideTheTargets()
    {
        Assert.Null(Judge(Keeping(Bound(), 11, 19, 11, 29), slots.Closed(ring, first.Value), slots.Closed(ring, second.Value)));

        var unproven = Judge(Keeping(Bound(), 11, 29, 11, 19), slots.Closed(ring, first.Value), slots.Closed(ring, second.Value));

        Assert.Equal(("n", "int >= 11 and <= 19"), (unproven?.Left, unproven?.Refinement));
        Assert.StartsWith("fails when ring.Capacity >= 20", Case(unproven), StringComparison.Ordinal);
    }

    [Fact]
    public void TheConditionProvesTwoValuesIdentical()
    {
        var proven = Knowing(Bound(), Equal(new Term(n), new Term(m)));

        Assert.Null(Judge(proven, slots.Closed(ring, first.Value), slots.Closed(ring, second.Value)));
        Assert.Null(Judge(proven, slots.ArrayOf(second.Value), slots.ArrayOf(first.Value)));
    }

    [Theory]
    [InlineData(false, "n", "Ring<n>")]
    [InlineData(true, "ring.Capacity", "Ring<ring.Capacity>")]
    public void AnExactRefusalNamesTheValueHeldByTheObject(bool rewritten, string heldName, string heldType)
    {
        var named = new LocalVariable(rewritten ? "n" : "m", slots.Int);
        var written = slots.Capture(named);
        var required = slots.Capture(named);
        var source = slots.Closed(ring, written.Value);
        var target = slots.Closed(ring, required.Value);
        var owner = new LocalVariable("ring", source);
        var instance = graphs.FactValues.Create(source, owner.Name, HandBuiltModel.Node());
        var current = rewritten ? graphs.FactValues.Create(slots.Int, named.Name, HandBuiltModel.Node()) : m;
        var state = FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(named, current).Set(written, current).Set(required, current)
                .Set(owner, instance).Set(new MemberHolder(instance, capacity), n),
        };

        var refused = SlotIdentity.Judge(state, HandBuiltRefinements.Read(owner), target, reading, meeting: new SlotMeeting([required]));

        Assert.NotNull(refused);
        Assert.Equal((heldName, named.Name), (refused.Left, refused.Right));
        Assert.Equal(heldType, refused.SourceSpelling);
        Assert.Null(refused.TargetSpelling);
        Assert.Contains(heldName, Case(refused), StringComparison.Ordinal);
        Assert.Contains(named.Name, Case(refused), StringComparison.Ordinal);
        Assert.DoesNotContain($"{named.Name} <= {named.Name} - 1", Case(refused), StringComparison.Ordinal);
    }

    [Fact]
    public void ARewrittenNameInTheFailingCaseStillNamesTheObjectSlotWhenTheOtherSideIsKnown()
    {
        var named = new LocalVariable("n", slots.Int);
        var written = slots.Capture(named);
        var required = slots.Capture(named);
        var source = slots.Closed(ring, written.Value);
        var target = slots.Closed(ring, required.Value);
        var owner = new LocalVariable("ring", source);
        var instance = graphs.FactValues.Create(source, owner.Name, HandBuiltModel.Node());
        var current = graphs.FactValues.Create(slots.Int, named.Name, HandBuiltModel.Node());
        var state = Knowing(FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(named, current).Set(written, n).Set(required, current)
                .Set(owner, instance).Set(new MemberHolder(instance, capacity), n),
        }, Equal(new Term(current), new Term(7)));

        var refused = SlotIdentity.Judge(state, HandBuiltRefinements.Read(owner), target, reading, meeting: new SlotMeeting([required]));

        Assert.NotNull(refused);
        Assert.Equal(("ring.Capacity", "7"), (refused.Left, refused.Right));
        Assert.Equal("Ring<ring.Capacity>", refused.SourceSpelling);
        Assert.Equal("Ring<7>", DiagnosticSnapshot.Type(refused.Target).Spelling);
        Assert.Contains("ring.Capacity", Case(refused), StringComparison.Ordinal);
        Assert.DoesNotContain("n <= 6", Case(refused), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "n", "pair.A", "Pair<n, n>", "n", "fails when pair.A <= n - 1")]
    [InlineData(true, "n", "pair.A", "Pair<7, 7>", "7", "fails when n == 7 and pair.A <= 6")]
    [InlineData(false, "m", "m", "Pair<n, n>", "n", "fails when pair.A <= n - 1")]
    public void BothSlotsInARefusalNameTheValueTheyHold(
        bool known, string secondHeldName, string secondSlotName, string targetType, string requiredName, string failingCase)
    {
        var pair = HandBuiltSlots.Generic(HandBuiltModel.Class("Pair<,>"), "A", slots.Int);
        var firstSlot = pair.TypeParametersList[0];
        var secondSlot = new TypeParameter("B", 1, pair.Scope, pair) { IsDependent = true, Domain = (MistType)slots.Int };
        pair.TypeParametersList.Add(secondSlot);
        var named = new LocalVariable("n", slots.Int);
        var writtenA = slots.Capture(named);
        var writtenB = slots.Capture(named);
        var required = slots.Capture(named);
        var source = slots.Closed(pair, writtenA.Value, writtenB.Value);
        var target = slots.Closed(pair, required.Value, required.Value);
        var owner = new LocalVariable("pair", source);
        var instance = graphs.FactValues.Create(source, owner.Name, HandBuiltModel.Node());
        var current = graphs.FactValues.Create(slots.Int, named.Name, HandBuiltModel.Node());
        var secondHeld = secondHeldName == named.Name ? n : m;
        var state = FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(named, current).Set(writtenA, n).Set(writtenB, n).Set(required, current)
                .Set(owner, instance).Set(new MemberHolder(instance, firstSlot), n).Set(new MemberHolder(instance, secondSlot), secondHeld),
        };
        if(known)
        {
            state = Knowing(state, Equal(new Term(current), new Term(7)));
        }

        var refused = SlotIdentity.Judge(state, HandBuiltRefinements.Read(owner), target, reading, meeting: new SlotMeeting([required]));

        Assert.NotNull(refused);
        Assert.Equal($"Pair<pair.A, {secondSlotName}>", refused.SourceSpelling);
        Assert.Equal(targetType, refused.TargetSpelling ?? DiagnosticSnapshot.Type(refused.Target).Spelling);
        Assert.Equal(("pair.A", requiredName), (refused.Left, refused.Right));
        Assert.Equal(failingCase, Case(refused));
    }

    [Fact]
    public void AFactAboutTheNameAfterItsCaptureLeavesTheKeptRefinementAsItWas()
    {
        var later = Knowing(Keeping(Bound(), 11, 29, 11, 19), Equal(new Term(n), new Term(15)));

        Assert.NotNull(Judge(later, slots.Closed(ring, first.Value), slots.Closed(ring, second.Value)));
    }

    [Fact]
    public void AnUnknownSlotOfAClassIsProvenByTheReadThroughTheValue()
    {
        var local = new LocalVariable("ring", slots.Closed(ring, UnknownType.Instance));
        var held = graphs.FactValues.Create(local.Type, "ring", HandBuiltModel.Node());
        var read = graphs.FactValues.Create(slots.Int, "ring.Capacity", HandBuiltModel.Node());
        var state = Keeping(Bound(), 11, 29, 11, 29) with { Bindings = Bound().Bindings.Set(local, held).Set(new MemberHolder(held, capacity), read) };
        var proven = Knowing(state, Fact.In(read, new IntegralSet([new IntegralInterval(12, 20)])));

        Assert.Null(SlotIdentity.Judge(proven, HandBuiltRefinements.Read(local), slots.Closed(ring, first.Value), reading));

        var unproven = SlotIdentity.Judge(state, HandBuiltRefinements.Read(local), slots.Closed(ring, first.Value), reading);

        Assert.Equal(("ring.Capacity", "int >= 11 and <= 29"), (unproven?.Left, unproven?.Refinement));
        Assert.NotNull(Case(unproven));
    }

    [Fact]
    public void ASlotTheSignatureGivesAReceiverClosedWithUnknownIsMetByThatReceiversOwnRead()
    {
        var local = new LocalVariable("ring", slots.Closed(ring, UnknownType.Instance));
        var held = graphs.FactValues.Create(local.Type, "ring", HandBuiltModel.Node());
        var read = graphs.FactValues.Create(slots.Int, "ring.Capacity", HandBuiltModel.Node());
        var state = Bound() with { Bindings = Bound().Bindings.Set(local, held).Set(new MemberHolder(held, capacity), read) };
        var unknown = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var argument = slots.Create(first);
        var own = new SlotMeeting([], Receiver: HandBuiltRefinements.Read(local)) { Declared = slots.ArrayOf(capacity) };

        Assert.Null(SlotIdentity.Judge(Knowing(state, Equal(new Term(n), new Term(read))), argument, slots.ArrayOf(unknown), reading, meeting: own));

        var unproven = SlotIdentity.Judge(state, argument, slots.ArrayOf(unknown), reading, meeting: own);

        Assert.Equal(("n", "ring.Capacity"), (unproven?.Left, unproven?.Right));
        Assert.Equal("int[ring.Capacity]", DiagnosticSnapshot.Type(unproven!.Target).Spelling);
        Assert.True(SlotIdentity.OwesThrough(own.Receiver, slots.ArrayOf(unknown), own.Declared));

        var elsewhere = own with { Declared = slots.ArrayOf(unknown) };

        Assert.Null(SlotIdentity.Judge(state, argument, slots.ArrayOf(unknown), reading, meeting: elsewhere));
        Assert.False(SlotIdentity.OwesThrough(own.Receiver, slots.ArrayOf(unknown), elsewhere.Declared));
        Assert.False(SlotIdentity.OwesThrough(own.Receiver, slots.ArrayOf(unknown)));
    }

    [Fact]
    public void ASlotAnInheritedSignatureGivesAReceiverClosedWithUnknownIsMetByThatReceiversOwnReadOfTheSlotItForwards()
    {
        var kid = HandBuiltSlots.Generic(HandBuiltModel.Class("Kid<>"), "C", slots.ZeroOrPositive);
        var forwarded = kid.TypeParametersList[0];
        ((ConcreteType)kid).BaseType = slots.Closed(ring, forwarded);
        var local = new LocalVariable("kid", slots.Closed(kid, UnknownType.Instance));
        var held = graphs.FactValues.Create(local.Type, "kid", HandBuiltModel.Node());
        var read = graphs.FactValues.Create(slots.Int, "kid.C", HandBuiltModel.Node());
        var state = Bound() with { Bindings = Bound().Bindings.Set(local, held).Set(new MemberHolder(held, forwarded), read) };
        var unknown = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var argument = slots.Create(first);
        var own = new SlotMeeting([], Receiver: HandBuiltRefinements.Read(local)) { Declared = slots.ArrayOf(capacity) };

        Assert.Null(SlotIdentity.Judge(Knowing(state, Equal(new Term(n), new Term(read))), argument, slots.ArrayOf(unknown), reading, meeting: own));

        var unproven = SlotIdentity.Judge(state, argument, slots.ArrayOf(unknown), reading, meeting: own);

        Assert.Equal(("n", "kid.C"), (unproven?.Left, unproven?.Right));
        Assert.True(SlotIdentity.OwesThrough(own.Receiver, slots.ArrayOf(unknown), own.Declared));
    }

    [Fact]
    public void ADependentParameterIsProvenByTheFactAboutIt()
    {
        var parameter = slots.Dependent("N");
        var buffer = HandBuiltSlots.Generic(HandBuiltModel.Class("Buffer<>"), "Size", slots.Int);
        var bound = graphs.FactValues.Create(slots.Int, "N", HandBuiltModel.Node());
        var state = FactState.Empty with { Bindings = Bindings.Empty.Set(parameter, bound) };
        var proven = Knowing(state, Equal(new Term(bound), new Term(5)));

        Assert.Null(Judge(proven, slots.Closed(buffer, parameter), slots.Closed(buffer, slots.Literal(5))));

        var unproven = Judge(state, slots.Closed(buffer, parameter), slots.Closed(buffer, slots.Literal(5)));

        Assert.Equal(("N", "5"), (unproven?.Left, unproven?.Right));
        Assert.Equal("fails when N <= 4", Case(unproven));
    }

    [Fact]
    public void ACaptureTheFactsKnowAsALiteralIsSpelledAsThatLiteral()
    {
        var seven = Keeping(Knowing(Bound(), Equal(new Term(n), new Term(7))), 7, 7, 8, 20);

        Assert.Null(Judge(seven, slots.ArrayOf(first.Value), slots.ArrayOf(slots.Literal(7))));
        Assert.Null(Judge(seven, slots.ArrayOf(slots.Literal(7)), slots.ArrayOf(first.Value)));

        var unproven = Judge(seven, slots.ArrayOf(first.Value), slots.ArrayOf(second.Value));

        Assert.Equal(("7", "int >= 8 and <= 20"), (unproven?.Left, unproven?.Refinement));
        Assert.Equal("int[7]", DiagnosticSnapshot.Type(unproven!.Source).Spelling);
        Assert.Equal("int[m]", DiagnosticSnapshot.Type(unproven.Target).Spelling);
        Assert.NotNull(Case(unproven));
    }

    [Fact]
    public void TwoLiteralsOweNoProofSinceTheClassifierDecidesThem()
    {
        Assert.Null(Judge(FactState.Empty, slots.ArrayOf(slots.Literal(3)), slots.ArrayOf(slots.Literal(5))));
        Assert.False(SlotIdentity.Owes(slots.ArrayOf(slots.Literal(3)), slots.ArrayOf(slots.Literal(5))));
    }

    [Fact]
    public void ASlotTheTargetLeavesUnknownOwesNothing()
    {
        Assert.Null(Unflowed(slots.Closed(ring, first.Value), slots.Closed(ring, UnknownType.Instance)));
        Assert.Null(Unflowed(slots.ArrayOf(first.Value), slots.ArrayOf(new UnknownValueType(slots.Int))));
        Assert.Null(Unflowed(slots.Closed(ring, first.Value), slots.Int));
    }

    [Fact]
    public void AnUnknownSlotIsShownAsTheReadThroughTheValue()
    {
        var unproven = Unflowed(slots.ArrayOf(new UnknownValueType(slots.Int)), slots.ArrayOf(slots.Literal(3)));

        Assert.Equal(("ring.Length", "3"), (unproven?.Left, unproven?.Right));
    }

    [Fact]
    public void AClosingIsJudgedThroughTheBaseItReachesTheTargetBy()
    {
        var parameter = new TypeParameter("Capacity", 0, new Scope(null), null) { IsDependent = true, Domain = (MistType)slots.Int };
        var wide = HandBuiltModel.Class("Wide<>", slots.Closed(ring, parameter));
        wide.TypeParametersList.Add(parameter);

        Assert.Null(Unflowed(slots.Closed(wide, first.Value), slots.Closed(ring, first.Value)));
        Assert.NotNull(Unflowed(slots.Closed(wide, first.Value), slots.Closed(ring, second.Value)));
        Assert.Null(Judge(Knowing(Bound(), Equal(new Term(n), new Term(m))), slots.Closed(wide, first.Value), slots.Closed(ring, second.Value)));
    }

    [Fact]
    public void ASlotThatFailedToResolveOwesNothing()
    {
        Assert.Null(Unflowed(slots.Closed(ring, first.Value), slots.Closed(ring, ErrorType.Instance)));
        Assert.Null(Unflowed(slots.Closed(ring, ErrorType.Instance), slots.Closed(ring, first.Value)));
    }

    [Fact]
    public void AnUnknownSlotIsOneValueWithACaptureTheFlowBoundToItsOwnRead()
    {
        var local = new LocalVariable("a", slots.ArrayOf(new UnknownValueType(slots.Int)));
        var other = new LocalVariable("other", slots.ArrayOf(new UnknownValueType(slots.Int)));
        var length = slots.Array.TypeParametersList[1];
        var read = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(local), "Length", slots.Int, member: new TypeResult(length));
        var inferred = new SlotCapture("a.Length", slots.Int, slots.Int, read, 7);
        var held = graphs.FactValues.Create(local.Type, "a", HandBuiltModel.Node());
        var measured = graphs.FactValues.Create(slots.Int, "a.Length", HandBuiltModel.Node());
        var unchanged = FactState.Empty with { Bindings = Bindings.Empty.Set(local, held).Set(new MemberHolder(held, length), measured).Set(inferred, measured) };
        var reassigned = unchanged with { Bindings = unchanged.Bindings.Set(local, graphs.FactValues.Create(local.Type, "a", HandBuiltModel.Node())) };
        var again = HandBuiltRefinements.Read(local, 3);

        var call = new SlotMeeting([inferred]);

        Assert.Null(SlotIdentity.Judge(unchanged, again, slots.ArrayOf(inferred.Value), reading, meeting: call));
        Assert.Null(SlotIdentity.Judge(unchanged, new ImplicitConversionExpression(HandBuiltModel.Node(), again, again.Type, []), slots.ArrayOf(inferred.Value), reading, meeting: call));
        var unproven = SlotIdentity.Judge(reassigned, again, slots.ArrayOf(inferred.Value), reading, meeting: call);

        Assert.NotNull(unproven);
        Assert.Equal(("a.Length", "earlier value of a.Length"), (unproven.Left, unproven.Right));
        Assert.Equal("int[earlier value of a.Length]", unproven.TargetSpelling);
        Assert.Equal(("other.Length", "a.Length"), SlotIdentity.Judge(unchanged, HandBuiltRefinements.Read(other), slots.ArrayOf(inferred.Value), reading, meeting: call) is { } apart ? (apart.Left, apart.Right) : (null, null));
        Assert.NotNull(SlotIdentity.Judge(FactState.Empty, again, slots.ArrayOf(inferred.Value), reading, meeting: call));
    }

    [Fact]
    public void AnUnknownSlotIsOneValueWithTheCaptureOfThatSameArgumentsReadWithNoFactsAtAll()
    {
        var argument = HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "Some(6)");
        var read = new MemberAccessExpression(HandBuiltModel.Node(), argument, "Capacity", slots.Int, member: new TypeResult(capacity));
        var inferred = new SlotCapture("Some(6).Capacity", slots.Int, slots.Int, new ImplicitConversionExpression(HandBuiltModel.Node(), read, slots.Int, []), 9);
        var again = HandBuiltRefinements.Local(argument.Type, "Some(6)", 2);

        Assert.Null(SlotIdentity.Judge(FactState.Empty, argument, slots.Closed(ring, inferred.Value)));
        Assert.Null(SlotIdentity.Judge(FactState.Empty, new ImplicitConversionExpression(HandBuiltModel.Node(), argument, argument.Type, []), slots.Closed(ring, inferred.Value)));
        Assert.NotNull(SlotIdentity.Judge(FactState.Empty, again, slots.Closed(ring, inferred.Value)));
    }

    [Fact]
    public void AnOptionalTargetIsJudgedByTheClosingItHolds()
    {
        var optional = new UnionType([slots.Closed(ring, second.Value), slots.Refinements.Built.Type("Void")]);

        Assert.NotNull(Unflowed(slots.Closed(ring, first.Value), optional));
        Assert.Null(Unflowed(slots.Closed(ring, second.Value), optional));
        Assert.Null(Judge(Knowing(Bound(), Equal(new Term(n), new Term(m))), slots.Closed(ring, first.Value), optional));
    }

    [Fact]
    public void AClosingOwesAProofOnlyWhereASlotPairIsNotOneObject()
    {
        Assert.True(SlotIdentity.Owes(slots.Closed(ring, first.Value), slots.Closed(ring, second.Value)));
        Assert.True(SlotIdentity.Owes(slots.Closed(ring, UnknownType.Instance), slots.Closed(ring, slots.Literal(3))));
        Assert.False(SlotIdentity.Owes(slots.Closed(ring, first.Value), slots.Closed(ring, first.Value)));
        Assert.False(SlotIdentity.Owes(slots.Closed(ring, first.Value), slots.Closed(ring, UnknownType.Instance)));
        Assert.False(SlotIdentity.Owes(slots.Int, slots.Closed(ring, first.Value)));
    }

    [Fact]
    public void ANestedUnknownSlotIsNotReadThroughTheOuterValue()
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var local = new LocalVariable("b", slots.Closed(box, slots.Closed(ring, UnknownType.Instance)));
        var held = graphs.FactValues.Create(local.Type, "b", HandBuiltModel.Node());
        var read = graphs.FactValues.Create(slots.Int, "b.Capacity", HandBuiltModel.Node());
        var state = Bound() with { Bindings = Bound().Bindings.Set(local, held).Set(new MemberHolder(held, capacity), read) };
        var claimed = Knowing(state, Equal(new Term(read), new Term(n)));

        var unproven = SlotIdentity.Judge(claimed, HandBuiltRefinements.Read(local), slots.Closed(box, slots.Closed(ring, first.Value)), reading);

        Assert.Equal(("unknown", "n"), (unproven?.Left, unproven?.Right));
        Assert.Null(unproven?.Proof);
        Assert.Null(SlotIdentity.Judge(claimed, HandBuiltRefinements.Read(local), slots.Closed(box, slots.Closed(ring, UnknownType.Instance)), reading));

        var seven = SlotIdentity.Judge(Knowing(claimed, Equal(new Term(n), new Term(7))), HandBuiltRefinements.Read(local), slots.Closed(box, slots.Closed(ring, first.Value)), reading);

        Assert.Equal(("unknown", "7"), (seven?.Left, seven?.Right));
        Assert.Equal("Box<Ring<7>>", DiagnosticSnapshot.Type(seven!.Target).Spelling);
        Assert.Null(SlotIdentity.Judge(claimed, HandBuiltRefinements.Local(slots.Closed(box, slots.Closed(ring, first.Value)), "c"), slots.Closed(box, slots.Closed(ring, first.Value)), reading));
    }

    private static MemberType Box()
    {
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        return box;
    }

    [Fact]
    public void ANestedSlotWrittenUnknownIsTheWholeDomainSoANarrowerNestedSlotDoesNotFitIt()
    {
        var box = Box();
        var length = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var four = slots.Closed(ring, slots.Literal(4));
        var any = slots.Closed(ring, UnknownType.Instance);
        var small = slots.Closed(ring, new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 0L, 99L, "Small"), null));

        var array = Judge(FactState.Empty, slots.Closed(slots.Array, four, length), slots.Closed(slots.Array, any, length));

        Assert.Equal(("4", "unknown"), (array?.Left, array?.Right));
        Assert.Equal("Ring<4>[]", DiagnosticSnapshot.Type(array!.Source).Spelling);
        Assert.Equal("Ring<unknown>[]", DiagnosticSnapshot.Type(array.Target).Spelling);
        Assert.Equal(("4", "unknown"), Judge(FactState.Empty, slots.Closed(box, four), slots.Closed(box, any)) is { } boxed ? (boxed.Left, boxed.Right) : (null, null));
        Assert.Equal(("Small", "unknown"), Judge(FactState.Empty, slots.Closed(box, small), slots.Closed(box, any)) is { } named ? (named.Left, named.Right) : (null, null));
        Assert.NotNull(Judge(Keeping(Bound(), 11, 29, 11, 29), slots.Closed(box, slots.Closed(ring, first.Value)), slots.Closed(box, any)));
        Assert.NotNull(Judge(FactState.Empty, slots.Closed(box, slots.Closed(slots.Array, four, length)), slots.Closed(box, slots.Closed(slots.Array, any, length))));
        Assert.Equal(("3", "unknown"), Judge(FactState.Empty, slots.Closed(box, slots.ArrayOf(slots.Literal(3))), slots.Closed(box, slots.ArrayOf(length))) is { } sized ? (sized.Left, sized.Right) : (null, null));
        Assert.True(SlotIdentity.Owes(slots.Closed(box, four), slots.Closed(box, any)));
        Assert.True(SlotIdentity.Owes(slots.Closed(box, slots.ArrayOf(slots.Literal(3))), slots.Closed(box, slots.ArrayOf(length))));
    }

    [Fact]
    public void TheWholeDomainNestedFitsOnlyTheWholeDomainAndATopLevelSlotWrittenUnknownStillOwesNothing()
    {
        var box = Box();
        var length = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var four = slots.Closed(ring, slots.Literal(4));
        var any = slots.Closed(ring, UnknownType.Instance);

        Assert.Null(Judge(FactState.Empty, slots.Closed(slots.Array, any, length), slots.Closed(slots.Array, any, length)));
        Assert.Null(Judge(FactState.Empty, slots.Closed(box, slots.Closed(slots.Array, any, length)), slots.Closed(box, slots.Closed(slots.Array, any, length))));
        Assert.Null(Judge(FactState.Empty, slots.Closed(box, slots.ArrayOf(length)), slots.Closed(box, slots.ArrayOf(length))));
        Assert.False(SlotIdentity.Owes(slots.Closed(box, any), slots.Closed(box, any)));
        Assert.Null(Judge(FactState.Empty, four, any));
        Assert.Null(Judge(FactState.Empty, slots.ArrayOf(slots.Literal(3)), slots.ArrayOf(length)));
        Assert.False(SlotIdentity.Owes(four, any));
        Assert.Null(Judge(FactState.Empty, slots.Closed(box, four), slots.Closed(box, UnknownType.Instance)));
        Assert.False(SlotIdentity.Owes(slots.Closed(box, four), slots.Closed(box, UnknownType.Instance)));
    }

    [Fact]
    public void ANestedSlotWrittenUnknownIsItsParametersDeclaredDomainSoThatDomainFitsItAndANarrowerOneDoesNot()
    {
        var box = Box();
        var sized = HandBuiltModel.Class("Sized<,>");
        sized.TypeParametersList.Add(new TypeParameter("Element", 0, sized.Scope, sized));
        sized.TypeParametersList.Add(new TypeParameter("Length", 1, sized.Scope, sized) { IsDependent = true, Domain = slots.ZeroOrPositive });
        var any = slots.Closed(sized, slots.Int, slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int));
        var whole = slots.Closed(sized, slots.Int, new RefinementArgument(slots.Int, slots.ZeroOrPositive, null));
        var three = slots.Closed(sized, slots.Int, slots.Literal(3));

        Assert.Null(Judge(FactState.Empty, slots.Closed(box, whole), slots.Closed(box, any)));
        Assert.Null(Judge(FactState.Empty, slots.Closed(box, any), slots.Closed(box, whole)));
        Assert.Null(SlotIdentity.Judge(FactState.Empty, HandBuiltRefinements.Local(whole, "ring"), any, reading, meeting: SlotMeeting.Equal));
        Assert.Equal(("3", "unknown"), Judge(FactState.Empty, slots.Closed(box, three), slots.Closed(box, any)) is { } narrower ? (narrower.Left, narrower.Right) : (null, null));
        Assert.NotNull(SlotIdentity.Judge(FactState.Empty, HandBuiltRefinements.Local(three, "ring"), any, reading, meeting: SlotMeeting.Equal));
    }
}
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RangeProofDecisionTests
{
    private readonly FactValues symbols = new();
    private readonly HandBuiltRefinements h = new();
    private readonly LiftedReturns lifted = new(new FlowGraphs());
    private readonly FactReading reader;
    private readonly LocalReferenceExpression numbers;
    private readonly LocalReferenceExpression window;
    private readonly Value held;
    private readonly Value range;

    public RangeProofDecisionTests()
    {
        reader = new FactReading(lifted, symbols);
        numbers = Local(h.Sequence(), "numbers");
        window = Local(h.Range, "window");
        held = Fresh(numbers.Type, "numbers");
        range = Fresh(h.Range, "window");
    }

    [Fact]
    public void FromEndKeepsTheEvaluatedMagnitudeWhenItsLocalAlreadyHoldsAnotherValue()
    {
        var magnitude = Local(h.Int, "distance");
        var earlier = new Term(Fresh(h.Int, "earlier"));
        var state = FactState.Empty with
        {
            Results = FactState.Empty.Results.SetItem(magnitude, earlier),
            Bindings = Bindings.Empty.Set(magnitude.Local, Fresh(h.Int, "later")),
        };
        var factory = new Method("FromEnd", h.Index, [new Parameter("value", h.Int)], new MemberModifiers { IsIntrinsic = true, IsStatic = true })
        {
            DeclaringType = h.Built.Type("Index"),
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), factory),
            [magnitude], h.Index, factory, [h.Int]);

        var captured = RangeKnowledge.Index(state, call);

        Assert.NotNull(captured);
        Assert.True(captured.FromEnd);
        Assert.Same(earlier, captured.Snapshot);
    }

    [Theory]
    [InlineData(1, false, 1, true, "Proven")]
    [InlineData(0, false, 5, false, "Proven")]
    [InlineData(5, true, 0, true, "Proven")]
    [InlineData(0, false, 6, false, "Violated")]
    [InlineData(6, true, 0, true, "Violated")]
    [InlineData(3, false, 2, false, "Violated")]
    public void AStoredRange_IsJudgedAgainstTheReceiversKnownLength(int start, bool startFromEnd, int end, bool endFromEnd, string expected)
    {
        var state = Stored(Sized(Bound(), held, Admitted.Exactly(5)), new StoredRange(Exact(start, startFromEnd), Exact(end, endFromEnd)));

        Assert.Equal(Enum.Parse<RangeSafety>(expected), Judge(state));
    }

    [Fact]
    public void AnInBoundsSlice_IsUnprovenWithoutAKnownLengthOrAStoredRange()
    {
        var stored = new StoredRange(Exact(0, false), Exact(1, false));

        Assert.Equal(RangeSafety.Proven, Judge(Stored(Sized(Bound(), held, Admitted.Exactly(5)), stored)));
        Assert.Equal(RangeSafety.Unknown, Judge(Stored(Bound(), stored)));
        Assert.Equal(RangeSafety.Unknown, Judge(Stored(Sized(Bound(), held, Admitted.Between(0, 5)), stored)));
        Assert.Equal(RangeSafety.Unknown, Judge(Sized(Bound(), held, Admitted.Exactly(5))));
    }

    [Theory]
    [InlineData(false, true, "Proven")]
    [InlineData(false, false, "Unknown")]
    [InlineData(true, false, "Proven")]
    [InlineData(true, true, "Unknown")]
    public void SymbolicBounds_AreProvenAgainstTheMeasuredLengthReadingFromEndOffsets(bool fromEnd, bool startFirst, string expected)
    {
        var (state, start, end) = Symbolic(fromEnd, startFirst);

        Assert.Equal(Enum.Parse<RangeSafety>(expected), Judge(Stored(state, new StoredRange(start, end))));
    }

    [Theory]
    [InlineData("no-snapshot")]
    [InlineData("no-measured-length")]
    public void SymbolicBounds_ProveNothingWithoutASnapshotOrAMeasuredLength(string missing)
    {
        var (state, start, end) = Symbolic(fromEnd: false, startFirst: true);
        if(missing == "no-snapshot")
        {
            start = start with { Snapshot = null };
        }
        else
        {
            state = state with { Bindings = state.Bindings.Remove([LengthOf(held)]) };
        }

        Assert.Equal(RangeSafety.Unknown, Judge(Stored(state, new StoredRange(start, end))));
    }

    [Theory]
    [InlineData("current", "Proven")]
    [InlineData("captured-earlier", "Unknown")]
    [InlineData("captured-typed", "Violated")]
    [InlineData("literal", "Violated")]
    public void TheReceiverLength_IsTheCapturedValuesOrTheReceiversOwn(string source, string expected)
    {
        var typed = Local(h.Sequence(length: 3), "numbers");
        var current = Fresh(typed.Type, "numbers");
        var earlier = Fresh(typed.Type, "earlier");
        var state = Stored(Sized(Bound() with { Bindings = Bound().Bindings.Set(typed.Local, current) }, current, Admitted.Exactly(10)),
            new StoredRange(Exact(0, false), Exact(5, false)));
        Expression receiver = typed;
        switch(source)
        {
            case "captured-earlier":
                state = Sized(state, earlier, Admitted.Between(3, 10)) with { Results = state.Results.SetItem(typed, new Term(earlier)) };
                break;
            case "captured-typed":
                state = state with { Results = state.Results.SetItem(typed, new Term(earlier)) };
                break;
            case "literal":
                receiver = new ArrayLiteralExpression(HandBuiltModel.Node(), h.Int, [h.Literal(1L), h.Literal(2L), h.Literal(3L)], h.Sequence());
                break;
        }

        Assert.Equal(Enum.Parse<RangeSafety>(expected), Judge(state, receiver));
    }

    [Theory]
    [InlineData("checked", true)]
    [InlineData("unchecked", false)]
    [InlineData("other-range", false)]
    [InlineData("other-length", false)]
    [InlineData("user-method", false)]
    [InlineData("conditional", false)]
    [InlineData("other-type", false)]
    public void AnOffsetAndLengthCheck_ProvesOnlyALaterSliceOfThatRangeAtThatLength(string variant, bool proven)
    {
        var other = Local(h.Range, "other");
        var state = Sized(Bound(), held, Admitted.Exactly(5));
        state = state with { Bindings = state.Bindings.Set(other.Local, Fresh(h.Range, "other")) };
        var check = variant switch
        {
            "checked" => Check(window, h.Literal(5L)),
            "other-range" => Check(other, h.Literal(5L)),
            "other-length" => Check(window, h.Literal(4L)),
            "user-method" => Check(window, h.Literal(5L), intrinsic: false),
            "conditional" => Check(window, h.Literal(5L), conditional: true),
            "other-type" => Check(window, h.Literal(5L), declaring: "Index"),
            _ => null,
        };
        if(check is not null)
        {
            state = RangeProof.AfterEvaluation(state, check, reader);
        }

        Assert.Equal(proven ? RangeSafety.Proven : RangeSafety.Unknown, Judge(state));
    }

    [Theory]
    [InlineData("measured-exact", true)]
    [InlineData("measured-interval", false)]
    [InlineData("argument-exact", true)]
    [InlineData("argument-interval", false)]
    public void TheCheckedLength_IsNormalizedOnBothSides(string variant, bool proven)
    {
        var size = Local(h.Int, "size");
        var value = Fresh(h.Int, "size");
        var exact = variant.EndsWith("exact", StringComparison.Ordinal);
        var state = Bound();
        Expression argument = h.Literal(5L);
        if(variant.StartsWith("measured", StringComparison.Ordinal))
        {
            var measured = Fresh(h.Int, "numbers.Length");
            state = state with { Bindings = state.Bindings.Set(LengthOf(held), measured), Bag = Pinned(state.Bag, measured, exact) };
        }
        else
        {
            state = Sized(state, held, Admitted.Exactly(5)) with { Bindings = state.Bindings.Set(size.Local, value), Bag = Pinned(state.Bag, value, exact) };
            argument = size;
        }

        state = RangeProof.AfterEvaluation(state, Check(window, argument), reader);

        Assert.Equal(proven ? RangeSafety.Proven : RangeSafety.Unknown, Judge(state));
    }

    private RangeSafety Judge(FactState state, Expression? receiver = null)
    {
        receiver ??= numbers;
        var slice = new IndexExpression(HandBuiltModel.Node(), receiver, window, receiver.Type) { ParameterType = h.Range };
        return RangeProof.Judge(state, slice, lifted, reader);
    }

    private FactState Bound()
    {
        return FactState.Empty with { Bindings = Bindings.Empty.Set(numbers.Local, held).Set(window.Local, range) };
    }

    private FactState Stored(FactState state, StoredRange stored)
    {
        return state with { Ranges = state.Ranges.SetItem(range, stored) };
    }

    private static FactState Sized(FactState state, Value value, Admitted length)
    {
        return state with { Details = state.Details.SetItem(value, Knowledge.Unknown with { Length = length }) };
    }

    private (FactState State, RangeBound Start, RangeBound End) Symbolic(bool fromEnd, bool startFirst)
    {
        var measured = Fresh(h.Int, "numbers.Length");
        var start = Fresh(h.Int, "start");
        var end = Fresh(h.Int, "end");
        var (lower, upper) = startFirst ? (start, end) : (end, start);
        var bag = Bag.Empty.Add(new Fact(new Term(lower).Scale(-1)))
            .Add(new Fact(new Term(lower).Subtract(new Term(upper))))
            .Add(new Fact(new Term(upper).Subtract(new Term(measured))));
        var state = Bound() with { Bindings = Bound().Bindings.Set(LengthOf(held), measured), Bag = bag };
        return (state, Offset(start, fromEnd), Offset(end, fromEnd));
    }

    private static RangeBound Offset(Value value, bool fromEnd)
    {
        return new RangeBound(Admitted.AtLeast(0), new LocalVariable(value.DisplayName, value.Type), fromEnd) { Snapshot = new Term(value) };
    }

    private static RangeBound Exact(long offset, bool fromEnd)
    {
        return new RangeBound(Admitted.Exactly(offset), null, fromEnd);
    }

    private MemberHolder LengthOf(Value value)
    {
        return new MemberHolder(value, FactReading.LengthMember(numbers.Type));
    }

    private static Bag Pinned(Bag bag, Value value, bool exact)
    {
        return exact
            ? bag.Add(new Fact(new Term(value).Subtract(new Term(5)), Relation.Equal))
            : bag.Add(new Fact(new Term(4).Subtract(new Term(value)))).Add(new Fact(new Term(value).Subtract(new Term(5))));
    }

    private InvocationExpression Check(Expression target, Expression length, bool intrinsic = true, bool conditional = false, string declaring = "Range")
    {
        var method = new Method("GetOffsetAndLength", h.Int, [new Parameter("length", h.Int)], new MemberModifiers { IsIntrinsic = intrinsic })
        { DeclaringType = h.Built.Type(declaring) };
        var member = new MemberAccessExpression(HandBuiltModel.Node(), target, method.Name, h.Int, isConditional: conditional);
        return new InvocationExpression(HandBuiltModel.Node(), member, [length], h.Int, method, [h.Int]);
    }

    private Value Fresh(IMistType type, string name)
    {
        return symbols.Create(type, name, HandBuiltModel.Node());
    }
}
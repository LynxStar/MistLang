using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal static class RangeProof
{
    public static RangeSafety Judge(FactState state, IndexExpression slice, LiftedReturns lifted, FactReading reader)
    {
        var length = CapturedLength(state, slice.Receiver, lifted);
        var range = FactFlow.Range(state, slice.Index, lifted);
        var intervals = range is null ? RangeSafety.Unknown : Lengths.SafetyOf(range, length);
        if(intervals != RangeSafety.Unknown)
        {
            return intervals;
        }

        if(Measure(ref state, slice.Receiver, length, reader) is not { } measured)
        {
            return RangeSafety.Unknown;
        }

        if(ValueOf(reader.Evaluated(ref state, slice.Index)) is { } held
            && state.Bindings.Get(new Validation(held, Normalize(state, measured))) is not null)
        {
            return RangeSafety.Proven;
        }

        return range is not null && Proves(state, range, measured) ? RangeSafety.Proven : RangeSafety.Unknown;
    }

    public static FactState AfterEvaluation(FactState state, Expression expression, FactReading reader)
    {
        if(expression is InvocationExpression
            {
                Method: { Name: "GetOffsetAndLength", Modifiers.IsIntrinsic: true, DeclaringType.FullyQualifiedName: "Standard.Range" },
                Receiver: MemberAccessExpression { IsConditional: false, Receiver: var range },
                Arguments: [var length],
            } && ValueOf(reader.Evaluated(ref state, range)) is { } value)
        {
            var measured = Normalize(state, reader.Evaluated(ref state, length));
            return state with { Bindings = state.Bindings.Set(new Validation(value, measured), value) };
        }

        return state;
    }

    private static bool Proves(FactState state, StoredRange range, Term length)
    {
        if(Offset(range.Start) is not { } from || Offset(range.End) is not { } to)
        {
            return false;
        }

        var start = range.Start.FromEnd ? length.Subtract(from) : from;
        var end = range.End.FromEnd ? length.Subtract(to) : to;
        Fact[] requirements = [new(from.Scale(-1)), new(to.Scale(-1)), new(start.Scale(-1)), new(start.Subtract(end)), new(end.Subtract(length))];
        var values = requirements.SelectMany(fact => fact.Term.Variables).ToHashSet();
        return Chain.Prove(state.Bag, [.. requirements.SelectMany(fact => fact.Denial())], values) is Proven;
    }

    private static Term? Offset(RangeBound bound)
    {
        return Lengths.Exact(bound.Values) is { } exact ? new Term(exact) : bound.Snapshot;
    }

    private static Admitted? CapturedLength(FactState state, Expression receiver, LiftedReturns lifted)
    {
        if(FactFlow.Holder(receiver) is { } holder && state.Results.TryGetValue(receiver, out var result)
            && ValueOf(result) is { } captured && !ReferenceEquals(captured, state.Bindings.Get(holder)))
        {
            return state.Details.GetValueOrDefault(captured)?.Length ?? Lengths.Typed(receiver.Type);
        }

        return FactFlow.Length(state, receiver, lifted);
    }

    private static Term? Measure(ref FactState state, Expression receiver, Admitted? length, FactReading reader)
    {
        if(Lengths.Exact(length) is { } exact)
        {
            return new Term(exact);
        }

        var term = reader.Evaluated(ref state, receiver);
        return ValueOf(term) is { } owner && state.Bindings.Get(new MemberHolder(owner, FactReading.LengthMember(receiver.Type))) is { } measured
            ? new Term(measured) : null;
    }

    private static Term Normalize(FactState state, Term length)
    {
        return ValueOf(length) is { } value && Lengths.Exact(FactState.AdmittedValues(state.Intervals(value))) is { } exact
            ? new Term(exact) : length;
    }

    private static Value? ValueOf(Term term)
    {
        return term is { Constant.IsZero: true, Variables: [var value] } && term.Multipliers[0].IsOne ? value : null;
    }

    private sealed record Validation(Value Range, Term Length);
}
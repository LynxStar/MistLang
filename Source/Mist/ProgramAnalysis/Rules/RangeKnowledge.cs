using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal static class RangeKnowledge
{
    public static RangeBound? Index(FactState state, Expression value, LiftedReturns? lifted = null)
    {
        if(value is ImplicitConversionExpression { Operator: null or { Modifiers.IsIntrinsic: true }, Operand: var converted } && RangeBound.IsIndex(value.Type))
        {
            return Offset(state, converted, fromEnd: false, lifted);
        }

        return value.Sequence switch
        {
            SequenceOperation.Offset(null, var fromEnd) => Default(fromEnd),
            SequenceOperation.Offset({ } magnitude, var fromEnd) => Offset(state, magnitude, fromEnd, lifted),
            SequenceOperation.Endpoint(var range, var isEnd) when FactFlow.Range(state, range, lifted) is { } known
                => isEnd ? known.End : known.Start,
            _ when value is UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operator: null or { Modifiers.IsIntrinsic: true }, Operand: var magnitude }
                => Offset(state, magnitude, fromEnd: true, lifted),
            _ => Offset(state, value, fromEnd: false, lifted),
        };
    }

    public static StoredRange? Range(FactState state, Expression value, LiftedReturns? lifted = null)
    {
        return value.Sequence is SequenceOperation.Bounds(var start, var end) ? Endpoints(state, start, end, lifted) : null;
    }

    private static StoredRange? Endpoints(FactState state, Expression? start, Expression? end, LiftedReturns? lifted)
    {
        var first = start is null ? Default(fromEnd: false) : Index(state, start, lifted);
        var last = end is null ? Default(fromEnd: true) : Index(state, end, lifted);
        return first is not null && last is not null ? new StoredRange(first, last) : null;
    }

    private static RangeBound Default(bool fromEnd)
    {
        return new RangeBound(Admitted.Exactly(0), null, fromEnd);
    }

    private static RangeBound? Offset(FactState state, Expression offset, bool fromEnd, LiftedReturns? lifted)
    {
        var bound = RangeBound.Of(offset, value => Captured(state, value, lifted),
            held => FactFlow.Holder(held) is { } holder && state.TryGetValue(holder, out var known) ? known.IndexValue : null,
            length => CapturedLength(state, length, lifted));
        if(bound is null || RangeBound.IsIndex(offset.Type))
        {
            return bound;
        }

        var snapshot = bound.Snapshot ?? Snapshot(state, offset);
        return bound with { FromEnd = fromEnd, Snapshot = Lengths.Exact(bound.Values) is null ? snapshot : null };
    }

    private static Admitted Captured(FactState state, Expression value, LiftedReturns? lifted)
    {
        var declared = (Requirement.ValuesOf(value.Type) ?? Admitted.Everything).And(lifted?.Produced(value) ?? Admitted.Everything);

        return Snapshot(state, value) is { Constant.IsZero: true, Variables: [var measured] } term && term.Multipliers[0].IsOne
            ? FactState.AdmittedValues(state.Intervals(measured)).And(declared)
            : declared;
    }

    private static RangeBound? CapturedLength(FactState state, Expression value, LiftedReturns? lifted)
    {
        if(value is not MemberAccessExpression access || !SlotReads.IsLength(access))
        {
            return null;
        }

        var length = FactFlow.Length(state, access.Receiver, lifted) ?? Admitted.AtLeast(0);
        var holder = FactFlow.Holder(access.Receiver);

        return Lengths.Exact(length) is not null ? new RangeBound(length, null, false)
            : holder is not null ? new RangeBound(length, new LengthSymbol(holder), false) { Snapshot = Snapshot(state, access) } : null;
    }

    private static Term? Snapshot(FactState state, Expression expression)
    {
        return state.Results.TryGetValue(expression, out var evaluated) ? evaluated
            : FactFlow.Holder(expression) is { } holder && state.Bindings.Get(holder) is { } captured ? new Term(captured) : null;
    }

    private sealed record LengthSymbol(object Holder);
}
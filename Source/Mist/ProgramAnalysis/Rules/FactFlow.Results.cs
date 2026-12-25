using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public static ResultCase? PayloadCase(FactState state, Expression expression)
    {
        if(state.Bag.Unreachable || PayloadTag(state, expression) is not { } tag || state.Bindings.Get(tag) is not { } succeeded)
        {
            return null;
        }

        return holds(0) ? ResultCase.Failure : holds(1) ? ResultCase.Success : null;

        bool holds(int answer)
        {
            var fact = new Fact(new Term(succeeded).Subtract(new Term(answer)), Relation.Equal);
            return Chain.Prove(state.Bag, fact.Denial(), fact.Term.Variables.ToHashSet()) is Proven;
        }
    }

    /// <summary>
    /// The tag of the Result whose payload the expression holds. The Result is named by the value that was read, so a
    /// test made after the payload was copied still settles the copy, and a write to the variable settles nothing about it.
    /// </summary>
    private static MemberHolder? PayloadTag(FactState state, Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression conversion => PayloadTag(state, conversion.Operand),
            CastExpression cast => PayloadTag(state, cast.Operand),
            AsExpression converted => PayloadTag(state, converted.Operand),
            ResultIdentityExpression identity => PayloadTag(state, identity.Operand),
            MemberAccessExpression { IsConditional: false, IsFailed: false } access when ResultTypes.IsPayload(access.Member) && ResultTypes.Of(access.Receiver.Type) is { } result
                => Evaluated(state, access.Receiver) is { } held ? new MemberHolder(held, result.TagProperty) : null,
            ReplaceExpression replace => state.TryGetValue(replace, out var replaced) ? replaced.PayloadTag : null,
            _ => Holder(expression) is { } holder && state.TryGetValue(holder, out var known) ? known.PayloadTag : null,
        };
    }

    private static Value? Evaluated(FactState state, Expression expression)
    {
        return state.Results.GetValueOrDefault(expression) is { Constant.IsZero: true, Variables: [var value] } term && term.Multipliers[0].IsOne ? value : null;
    }

    private static FactState RememberPayload(FactState state, object holder, MemberHolder? tag)
    {
        return state.Bindings.Get(holder) is { } value
            ? state.SetItem(holder, (state.Details.GetValueOrDefault(value) ?? Knowledge.Unknown) with { PayloadTag = tag, Slice = state.Ranges.GetValueOrDefault(value) })
            : state;
    }
}
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleLiteralConversion
{
    public static IReadOnlyList<IMistType>? Slots(TupleLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return Slots(literal.Elements.Count, target, interner);
    }

    public static IReadOnlyList<IMistType>? Slots(int arity, IMistType target, TypeInterner interner)
    {
        return TupleTargets.Slots(arity, target, new TupleFacts(interner));
    }

    internal static bool HasSlots(int arity, IMistType target, TypeInterner interner)
    {
        return TupleTargets.HasSlots(arity, target, new TupleFacts(interner));
    }

    public static bool Fits(
        Expression value, IMistType target, TypeInterner interner, Func<Expression, IMistType, bool?>? decideElement = null)
    {
        return value is TupleLiteralExpression literal && Target(literal, target, interner, decideElement) is not null;
    }

    public static IMistType? Target(
        TupleLiteralExpression literal, IMistType target, TypeInterner interner,
        Func<Expression, IMistType, bool?>? decideElement = null, ILambdaTrials? lambdas = null)
    {
        return TupleTargets.Target(literal, target, new TupleFacts(interner), ElementRule.Of(decideElement), TupleLambdas.Of(lambdas));
    }

    public static int Compare(
        TupleLiteralExpression tuple, IMistType left, IMistType right, TypeInterner interner, ILambdaTrials? lambdas = null)
    {
        return TupleTargets.Compare(tuple, left, right, new TupleFacts(interner), TupleLambdas.Of(lambdas));
    }

    public static IMistType? RefinementTarget(Expression element, IMistType slot, TypeInterner interner)
    {
        return TupleTargets.RefinementTarget(element, slot, new TupleFacts(interner));
    }

    internal static bool FitsElement(
        Expression element, IMistType slot, TypeInterner interner,
        Func<Expression, IMistType, bool?>? decideElement = null, ILambdaTrials? lambdas = null)
    {
        return TupleTargets.FitsElement(element, slot, new TupleFacts(interner), ElementRule.Of(decideElement), TupleLambdas.Of(lambdas));
    }

    private sealed class ElementRule(Func<Expression, IMistType, bool?> decide) : ITupleElementRule
    {
        public static ElementRule? Of(Func<Expression, IMistType, bool?>? decide)
        {
            return decide is null ? null : new ElementRule(decide);
        }

        public bool? Decide(IFailureValue element, IMistType slot)
        {
            return decide((Expression)element, slot);
        }
    }
}
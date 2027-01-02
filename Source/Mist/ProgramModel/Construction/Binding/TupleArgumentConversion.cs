using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleArgumentConversion
{
    internal readonly record struct Trials(ILambdaTrials? Lambdas, IContextualExpressionTrials? Contextual, Func<IMistType, IMistType>? ConstructTask)
    {
        internal Action<EnumBoundRefusal>? AdmitRefusal { get; init; }
    }

    public static bool IsDeferred(Expression expression)
    {
        return TupleArguments.IsDeferred(expression, TupleElements.Instance);
    }

    public static bool HasDeferredType(IMistType type)
    {
        return TupleArguments.HasDeferredType(type, TupleElements.Instance);
    }

    public static bool Accepts(
        TupleLiteralExpression tuple, IMistType target, TypeInterner interner, Trials trials = default, bool targetIsFailed = false)
    {
        return TupleArguments.Accepts(tuple, target, new TupleFacts(interner), new ElementTrials(interner, trials), targetIsFailed);
    }

    public static IMistType? Target(
        TupleLiteralExpression tuple, IMistType parameter, TypeInterner interner, Trials trials,
        Func<Expression, IMistType, bool>? fitsValue = null, bool targetIsFailed = false)
    {
        return TupleArguments.Target(tuple, parameter, new TupleFacts(interner), new ElementTrials(interner, trials),
            fitsValue is null ? null : new ValueRule(fitsValue), targetIsFailed);
    }

    public static bool NeedsLambdaTarget(UnboundLambdaExpression lambda, IMistType? target, TypeInterner interner)
    {
        return TupleArguments.NeedsLambdaTarget(lambda, target, new TupleFacts(interner), new ElementTrials(interner, default));
    }

    private sealed class ElementTrials(TypeInterner interner, Trials trials) : ITupleTrials
    {
        public ITupleLambdas? Lambdas { get; } = TupleLambdas.Of(trials.Lambdas);

        public bool IsUnbound(IMistType lambda)
        {
            return lambda is UnboundLambdaType;
        }

        public bool IsFailed(IMistType slot)
        {
            return slot is ErrorType;
        }

        public bool HasLambdaShape(IMistType slot)
        {
            return ContextualLambdaTarget.Of(slot, interner) is not null;
        }

        public bool IsContextual(IFailureValue value)
        {
            return value is UnboundContextualExpression;
        }

        public bool IsMethodGroup(IFailureValue value)
        {
            return value is MethodGroupExpression;
        }

        public bool? ContextualFits(IFailureValue value, IMistType slot)
        {
            return trials.Contextual?.Fits((UnboundContextualExpression)value, slot);
        }

        public bool GroupFits(IFailureValue group, IMistType slot)
        {
            return MethodGroupConversion.Accepts((MethodGroupExpression)group, slot, interner, trials.ConstructTask, trials.AdmitRefusal);
        }

        public bool ResultAccepts(IFailureValue tuple, IMistType target)
        {
            return ResultTypes.Of(target)?.Select((TupleLiteralExpression)tuple, interner, trials) is not null;
        }

        public bool CastAccepts(IFailureValue tuple, IMistType target)
        {
            return CastOperatorSelection.Implicit((TupleLiteralExpression)tuple, target, interner, trials: trials).Count > 0;
        }
    }

    private sealed class ValueRule(Func<Expression, IMistType, bool> fits) : ITupleValueRule
    {
        public bool Fits(IFailureValue element, IMistType slot)
        {
            return fits((Expression)element, slot);
        }
    }
}
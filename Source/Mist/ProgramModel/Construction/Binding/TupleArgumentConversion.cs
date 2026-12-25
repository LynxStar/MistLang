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
        return expression switch
        {
            UnboundLambdaExpression => true,
            TupleLiteralExpression tuple => tuple.Elements.Any(IsDeferred),
            _ => HasDeferredType(expression.Type),
        };
    }

    public static bool HasDeferredType(IMistType type)
    {
        return type switch
        {
            UnboundLambdaType or UnboundContextualType or MethodGroupType => true,
            ITupleType tuple => tuple.ElementTypes.Any(HasDeferredType),
            _ => false,
        };
    }

    public static bool Accepts(
        TupleLiteralExpression tuple, IMistType target, TypeInterner interner, Trials trials = default, bool targetIsFailed = false)
    {
        return Target(tuple, target, interner, trials, targetIsFailed: targetIsFailed) is not null
            || ResultTypes.Of(target)?.Select(tuple, interner, trials) is not null
            || CastOperatorSelection.Implicit(tuple, target, interner, trials: trials).Count > 0;
    }

    public static IMistType? Target(
        TupleLiteralExpression tuple, IMistType parameter, TypeInterner interner, Trials trials,
        Func<Expression, IMistType, bool>? fitsValue = null, bool targetIsFailed = false)
    {
        var (lambdas, contextual, constructTask) = trials;
        return TupleLiteralConversion.Target(tuple, parameter, interner, (element, slot) => element switch
        {
            UnboundLambdaExpression when targetIsFailed && slot is ErrorType => true,
            UnboundLambdaExpression lambda when lambda.Type is UnboundLambdaType
                || (lambdas is not null && NeedsLambdaTarget(lambda, slot, interner))
                => lambdas?.Fits(lambda, slot) ?? (ContextualLambdaTarget.Of(slot, interner) is not null),
            UnboundContextualExpression value => contextual?.Fits(value, slot) ?? true,
            MethodGroupExpression group => MethodGroupConversion.Accepts(group, slot, interner, constructTask, trials.AdmitRefusal),
            TupleLiteralExpression nested when fitsValue is not null
                => fitsValue?.Invoke(nested, slot) == true || Target(nested, slot, interner, trials, fitsValue) is not null,
            TupleLiteralExpression nested when Accepts(nested, slot, interner, trials, targetIsFailed) => true,
            TupleLiteralExpression nested when HasDeferredType(nested.Type) => false,
            _ => fitsValue?.Invoke(element, slot),
        }, lambdas);
    }

    public static bool NeedsLambdaTarget(UnboundLambdaExpression lambda, IMistType? target, TypeInterner interner)
    {
        return lambda.Type is UnboundLambdaType
            || (target is not null && ContextualLambdaTarget.Of(target, interner) is not null
                && !ConversionClassifier.IsImplicit(lambda.Type, target, interner));
    }
}
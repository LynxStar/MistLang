using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleArgumentConversion
{
    public static bool IsDeferred(Expression expression)
    {
        return HasDeferredType(expression.Type);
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

    public static bool Fits(
        TupleLiteralExpression tuple, IMistType parameter, TypeInterner interner,
        ILambdaTrials? lambdas, IContextualExpressionTrials? contextual, Func<IMistType, IMistType>? constructTask)
    {
        return TupleLiteralConversion.Fits(tuple, parameter, interner, (element, slot) => element switch
        {
            UnboundLambdaExpression lambda => lambdas?.Fits(lambda, slot) ?? ContextualLambdaTarget.Of(slot, interner) is not null,
            UnboundContextualExpression value => contextual?.Fits(value, slot) ?? true,
            MethodGroupExpression group => MethodGroupConversion.Accepts(group, slot, interner, constructTask),
            TupleLiteralExpression nested when IsDeferred(nested) => Fits(nested, slot, interner, lambdas, contextual, constructTask),
            _ => null,
        });
    }
}
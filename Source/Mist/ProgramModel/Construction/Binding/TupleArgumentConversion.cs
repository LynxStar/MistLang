using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleArgumentConversion
{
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

    public static bool Fits(
        TupleLiteralExpression tuple, IMistType parameter, TypeInterner interner,
        ILambdaTrials? lambdas, IContextualExpressionTrials? contextual, Func<IMistType, IMistType>? constructTask,
        bool admitLambdaResultConversion = false)
    {
        return TupleLiteralConversion.Fits(tuple, parameter, interner, (element, slot) => element switch
        {
            UnboundLambdaExpression lambda when lambda.Type is UnboundLambdaType
                || (admitLambdaResultConversion && NeedsLambdaTarget(lambda, slot, interner))
                => lambdas?.Fits(lambda, slot) ?? ContextualLambdaTarget.Of(slot, interner) is not null,
            UnboundContextualExpression value => contextual?.Fits(value, slot) ?? true,
            MethodGroupExpression group => MethodGroupConversion.Accepts(group, slot, interner, constructTask),
            TupleLiteralExpression nested when HasDeferredType(nested.Type)
                => Fits(nested, slot, interner, lambdas, contextual, constructTask, admitLambdaResultConversion),
            _ => null,
        });
    }

    public static int Compare(TupleLiteralExpression tuple, IMistType left, IMistType right, TypeInterner interner)
    {
        if(ConversionRelation.IsIdentity(tuple.Type, left) || ConversionRelation.IsIdentity(tuple.Type, right)
            || TupleLiteralConversion.Slots(tuple, left, interner) is not { } leftSlots
            || TupleLiteralConversion.Slots(tuple, right, interner) is not { } rightSlots)
        {
            return OverloadResolution.CompareConversions(tuple.Type, left, right);
        }

        var better = 0;
        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            var element = tuple.Elements[i];
            var comparison = element is TupleLiteralExpression nested
                ? Compare(nested, leftSlots[i], rightSlots[i], interner)
                : CompareElement(element.Type, leftSlots[i], rightSlots[i], interner);
            if(comparison != 0)
            {
                if(better != 0 && better != comparison)
                {
                    return 0;
                }

                better = comparison;
            }
        }

        return better;
    }

    private static int CompareElement(IMistType argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var comparison = OverloadResolution.CompareConversions(argument, left, right);
        if(comparison != 0 || (left is not TypeParameter && right is not TypeParameter))
        {
            return comparison;
        }

        var leftReachesRight = ConversionClassifier.IsFree(left, right, interner);
        var rightReachesLeft = ConversionClassifier.IsFree(right, left, interner);
        return leftReachesRight == rightReachesLeft ? 0 : leftReachesRight ? -1 : 1;
    }

    public static bool NeedsLambdaTarget(UnboundLambdaExpression lambda, IMistType? target, TypeInterner interner)
    {
        return lambda.Type is UnboundLambdaType
            || (target is not null && ContextualLambdaTarget.Of(target, interner) is not null
                && !ConversionClassifier.IsImplicit(lambda.Type, target, interner));
    }
}
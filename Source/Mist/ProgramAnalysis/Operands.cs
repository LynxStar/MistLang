using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

internal static class Operands
{
    public static Expression Unwrapped(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Unwrapped(conversion.Operand),
            CastExpression { Operator: null } cast => Unwrapped(cast.Operand),
            AsExpression converted => Unwrapped(converted.Operand),
            _ => expression,
        };
    }

    public static IEnumerable<Expression> Selected(Expression expression)
    {
        return Unwrapped(expression) switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => Selected(arm.Result)),
            CoalesceExpression coalesce => Selected(coalesce.Left).Concat(Selected(coalesce.Right)),
            var leaf => [leaf],
        };
    }

    public static IEnumerable<Expression> SelectedPayloads(Expression expression)
    {
        return Selected(expression).SelectMany(leaf => leaf switch
        {
            ResultConstructionExpression construction => SelectedPayloads(construction.Payload),
            ResultIdentityExpression identity => SelectedPayloads(identity.Operand),
            _ => [leaf],
        });
    }

    public static Expression? ReceiverOf(InvocationExpression invocation)
    {
        return invocation.Receiver switch
        {
            MemberAccessExpression access => access.Receiver,
            FunctionReferenceExpression function => function.Receiver,
            MethodGroupExpression group => group.Receiver,
            _ => null,
        };
    }
}
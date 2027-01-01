using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Model.Expressions;

internal readonly record struct OperandConversion(Expression Site, Expression Operand, CastOperator? Operator)
{
    public bool CanNarrow => Operator is null && Site is CastExpression or AsExpression;
}

internal static class Operands
{
    public static OperandConversion? Conversion(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression conversion => new(conversion, conversion.Operand, conversion.Operator),
            CastExpression cast => new(cast, cast.Operand, cast.Operator),
            AsExpression view => new(view, view.Operand, null),
            _ => null,
        };
    }

    public static IReadOnlyList<Expression>? Alternatives(Expression expression)
    {
        return expression switch
        {
            SwitchExpression choice => [.. choice.Arms.Select(arm => arm.Result)],
            CoalesceExpression coalesce => [coalesce.Left, coalesce.Right],
            _ => null,
        };
    }

    public static Expression Unwrapped(Expression expression)
    {
        while(Conversion(expression) is { Operator: null } conversion)
        {
            expression = conversion.Operand;
        }

        return expression;
    }

    public static IEnumerable<Expression> Selected(Expression expression)
    {
        var value = Unwrapped(expression);
        return Alternatives(value)?.SelectMany(Selected) ?? [value];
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
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class AsyncOperators
{
    public static Method? Called(Expression expression)
    {
        return expression switch
        {
            BinaryExpression binary => binary.Operator,
            UnaryExpression unary => unary.Operator,
            CompoundAssignmentExpression compound => compound.Operator,
            CastExpression cast => cast.Operator,
            ImplicitConversionExpression conversion => conversion.Operator,
            _ => null,
        };
    }

    public static bool Applies(Method? method)
    {
        return method is Operator or CastOperator && AsyncPromotion.EmitsAsync(method);
    }

    public static string Name(Method operation)
    {
        return $"__{(operation is CastOperator ? "Convert" : "Operator")}_{operation.DeclarationNode?.Span.Start ?? 0}";
    }

    public static bool LeavesUnpaired(Operator op)
    {
        var partner = op.Kind switch
        {
            OperatorKind.LessThan => OperatorKind.GreaterThan,
            OperatorKind.GreaterThan => OperatorKind.LessThan,
            OperatorKind.LessThanOrEqual => OperatorKind.GreaterThanOrEqual,
            OperatorKind.GreaterThanOrEqual => OperatorKind.LessThanOrEqual,
            OperatorKind.EqualEqual => OperatorKind.NotEqual,
            OperatorKind.NotEqual => OperatorKind.EqualEqual,
            _ => (OperatorKind?)null,
        };
        return partner is not null && op.DeclaringType?.OperatorsList.Exists(other => other.Kind == partner && !Applies(other)
            && ConstraintClosureMap.Same(op.ParametersList.ConvertAll(parameter => parameter.Type), other.ParametersList.ConvertAll(parameter => parameter.Type))) == true;
    }
}
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding;

internal static class BitwiseOperands
{
    public static (Expression Left, Expression Right) Contextualize(BinaryOperatorKind kind, Expression left, Expression right)
    {
        if(BitwiseOperators.IsShift(kind))
        {
            return (left, right);
        }

        return Retype(right, left.Type) is { } contextualRight ? (left, contextualRight)
            : Retype(left, right.Type) is { } contextualLeft ? (contextualLeft, right) : (left, right);
    }

    public static Expression ComplementOperand(Expression operand, IMistType? target)
    {
        return target is null ? operand : Retype(operand, target) ?? operand;
    }

    private static Expression? Retype(Expression expression, IMistType target)
    {
        target = OperatorAdmissibility.Underlying(target);
        if(BitwiseOperators.Width(target) == 0)
        {
            return null;
        }

        if(expression is UnaryExpression { OperatorKind: UnaryOperatorKind.BitwiseNot } unary
            && Retype(unary.Operand, target) is { } operand)
        {
            return new UnaryExpression(unary.Node, UnaryOperatorKind.BitwiseNot, operand, target);
        }

        if(IntegralConstant.Fold(expression) is not { } value)
        {
            return null;
        }

        var boxed = target.FullyQualifiedName == WellKnownTypes.Char.FullyQualifiedName && value >= 0 && value <= char.MaxValue
            ? (char)value : IntegralConstant.Box(value, target);
        return boxed is not null ? new LiteralExpression(expression.Node, boxed, target) : null;
    }
}
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Expressions;

internal enum UnaryOperatorKind
{
    Negate,
    LogicalNot,
    FromEnd,
    BitwiseNot
}

internal enum BinaryOperatorKind
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Modulo,

    BitwiseAnd,
    BitwiseOr,
    ExclusiveOr,
    LeftShift,
    RightShift,

    Equal,
    NotEqual,
    LessThan,
    GreaterThan,
    LessThanOrEqual,
    GreaterThanOrEqual,

    LogicalAnd,
    LogicalOr,

    Concatenate,

    SetFlags
}

internal static class OperatorForms
{
    public static bool IsShift(BinaryOperatorKind kind)
    {
        return kind == BinaryOperatorKind.LeftShift || kind == BinaryOperatorKind.RightShift;
    }

    public static bool IsBitwise(BinaryOperatorKind kind)
    {
        return IsShift(kind) || kind == BinaryOperatorKind.BitwiseAnd || kind == BinaryOperatorKind.BitwiseOr
            || kind == BinaryOperatorKind.ExclusiveOr;
    }

    public static bool IsEquality(BinaryOperatorKind kind)
    {
        return kind == BinaryOperatorKind.Equal || kind == BinaryOperatorKind.NotEqual;
    }

    public static bool IsOrdering(BinaryOperatorKind kind)
    {
        return kind == BinaryOperatorKind.LessThan || kind == BinaryOperatorKind.GreaterThan
            || kind == BinaryOperatorKind.LessThanOrEqual || kind == BinaryOperatorKind.GreaterThanOrEqual;
    }

    public static bool IsLogical(BinaryOperatorKind kind)
    {
        return kind == BinaryOperatorKind.LogicalAnd || kind == BinaryOperatorKind.LogicalOr;
    }

    public static OperatorKind? Declared(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.Add => OperatorKind.Plus,
            BinaryOperatorKind.Subtract => OperatorKind.Minus,
            BinaryOperatorKind.Multiply => OperatorKind.Star,
            BinaryOperatorKind.Divide => OperatorKind.Slash,
            BinaryOperatorKind.Modulo => OperatorKind.Modulo,
            BinaryOperatorKind.Equal => OperatorKind.EqualEqual,
            BinaryOperatorKind.NotEqual => OperatorKind.NotEqual,
            BinaryOperatorKind.LessThan => OperatorKind.LessThan,
            BinaryOperatorKind.GreaterThan => OperatorKind.GreaterThan,
            BinaryOperatorKind.LessThanOrEqual => OperatorKind.LessThanOrEqual,
            BinaryOperatorKind.GreaterThanOrEqual => OperatorKind.GreaterThanOrEqual,
            _ => null
        };
    }

    public static OperatorKind? DeclaredUnary(UnaryOperatorKind kind)
    {
        return kind switch
        {
            UnaryOperatorKind.Negate => OperatorKind.Minus,
            UnaryOperatorKind.LogicalNot => OperatorKind.Exclamation,
            _ => null
        };
    }
}
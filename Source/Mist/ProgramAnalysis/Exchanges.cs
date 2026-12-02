using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What an exchange operator stores, as the target and value pairs a rule judging <c>target = value</c> already
/// judges: a swap stores each operand's old value in the other, and a replace stores its value in its slot. A take
/// is the assignment of a replace (<see cref="ReplaceExpression"/>), so its receiving location is an ordinary
/// assignment's target.
/// </summary>
internal static class Exchanges
{
    public static IReadOnlyList<(Expression Target, Expression Value)> Stores(object node)
    {
        return node switch
        {
            SwapExpression swap => [(swap.Left, swap.Right), (swap.Right, swap.Left)],
            ReplaceExpression replace => [(replace.Slot, replace.Value)],
            _ => [],
        };
    }

    public static IReadOnlyList<Expression> Written(object node)
    {
        return node switch
        {
            SwapExpression swap => [swap.Left, swap.Right],
            ReplaceExpression replace => [replace.Slot],
            _ => [],
        };
    }

    public static ReplaceExpression? TakeOf(AssignmentExpression assignment)
    {
        return Unconverted(assignment.Value) as ReplaceExpression is { IsTake: true } take ? take : null;
    }

    public static Expression Unconverted(Expression value)
    {
        return value is ImplicitConversionExpression conversion ? Unconverted(conversion.Operand) : value;
    }
}
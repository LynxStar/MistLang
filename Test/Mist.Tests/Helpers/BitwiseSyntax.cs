using System.Globalization;
using Mist.Generated;

namespace Mist.Tests.Helpers;

internal static class BitwiseSyntax
{
    public static BitwiseOrNode Wrap(AdditiveNode node)
    {
        return new BitwiseOrNode { Left = new BitwiseXorNode { Left = new BitwiseAndNode { Left = new ShiftNode { Left = node } } } };
    }

    public static BitwiseXorNode Bound(VoidCoalescingNode node)
    {
        return ((RelationalComparisonRelationalNode)node.Left.Left.Left.Left).Left.Left;
    }

    public static UnaryNode Number(int value)
    {
        return Operand(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token(value.ToString(CultureInfo.InvariantCulture)) });
    }

    public static UnaryNode Name(string name)
    {
        return Operand(BindingFragments.Identifier(name));
    }

    public static UnaryNode Not(UnaryNode operand)
    {
        return new BitwiseNotUnaryNode { Operand = operand };
    }

    public static UnaryNode And(UnaryNode left, UnaryNode right)
    {
        return Grouped(left, and => and.Left.Shifts = [Term(right).Left.Left]);
    }

    public static UnaryNode Xor(UnaryNode left, UnaryNode right)
    {
        return Grouped(left, xor => xor.BitwiseAnds = [Term(right).Left]);
    }

    public static UnaryNode Or(UnaryNode left, UnaryNode right)
    {
        var expression = (AssignmentFormExpressionNode)BindingFragments.Expression(left);
        ((RelationalComparisonRelationalNode)expression.Assignment.Target.Left.Left.Left.Left).Left.BitwiseXors = [Term(right)];
        return Operand(new ParenthesizedExpressionPrimaryNode { Inner = expression });
    }

    public static UnaryNode Shifted(UnaryNode left, UnaryNode count)
    {
        return Grouped(left, shift => shift.Left.Left.Group0 = [new ShiftNodeGroup0 { Operator = new LeftShiftShiftOperatorNode(), Right = Term(count).Left.Left.Left }]);
    }

    private static UnaryNode Operand(PrimaryNode primary)
    {
        return new PostfixExpressionUnaryNode { Primary = new PostfixNode { Target = primary } };
    }

    private static BitwiseXorNode Term(UnaryNode operand)
    {
        return Bound(((AssignmentFormExpressionNode)BindingFragments.Expression(operand)).Assignment.Target);
    }

    private static UnaryNode Grouped(UnaryNode left, Action<BitwiseXorNode> extend)
    {
        var expression = (AssignmentFormExpressionNode)BindingFragments.Expression(left);
        extend(Bound(expression.Assignment.Target));
        return Operand(new ParenthesizedExpressionPrimaryNode { Inner = expression });
    }
}
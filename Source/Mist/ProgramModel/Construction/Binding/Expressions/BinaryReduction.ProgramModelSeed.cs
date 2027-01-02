using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IBinarySteps
{
    IFailureValue Unary(UnaryNode node);
    IFailureValue Range(RangeExpressionRangeNode node, IFailureValue? start, IFailureValue? end);
    IFailureValue Binary(SyntaxNode node, IFailureValue left, BinaryOperatorKind kind, IFailureValue right);
    BinaryOperatorKind Arithmetic(Token token);
    void Separated(ShiftOperatorNode node, string message);
    BinaryOperatorKind? Top();
    void Push(SyntaxNode node, IFailureValue left, BinaryOperatorKind kind);
    IFailureValue Combine(IFailureValue right);
    RecoveredInfix? Recover(UnaryNode node);
    IFailureValue InvalidChain();
    IFailureValue? EnumMember(IdentifierExpressionPrimaryNode node);
}

internal static class BinaryReduction
{
    public static int Precedence(BinaryOperatorKind kind)
    {
        if(kind == BinaryOperatorKind.ExclusiveOr)
        {
            return 1;
        }

        if(kind == BinaryOperatorKind.BitwiseAnd)
        {
            return 2;
        }

        if(kind == BinaryOperatorKind.LeftShift || kind == BinaryOperatorKind.RightShift)
        {
            return 3;
        }

        if(kind == BinaryOperatorKind.Add || kind == BinaryOperatorKind.Subtract)
        {
            return 4;
        }

        if(kind == BinaryOperatorKind.Multiply || kind == BinaryOperatorKind.Divide || kind == BinaryOperatorKind.Modulo)
        {
            return 5;
        }

        return 0;
    }

    public static IFailureValue Flag(bool unresolved, SyntaxNode node, IFailureValue value, IBinarySteps steps)
    {
        if(unresolved && node is IdentifierExpressionPrimaryNode name)
        {
            return steps.EnumMember(name) ?? value;
        }

        return value;
    }

    public static IFailureValue Or(BitwiseOrNode node, IBinarySteps steps)
    {
        var left = Xor(node.Left, steps);
        for(var i = 0; i < node.BitwiseXors.Length; i = i + 1)
        {
            left = steps.Binary(node, left, BinaryOperatorKind.BitwiseOr, Xor(node.BitwiseXors[i], steps));
        }

        return left;
    }

    public static IFailureValue Xor(BitwiseXorNode node, IBinarySteps steps)
    {
        var current = And(node.Left, steps);
        for(var i = 0; i < node.BitwiseAnds.Length; i = i + 1)
        {
            Pending(node, current, BinaryOperatorKind.ExclusiveOr, steps);
            current = And(node.BitwiseAnds[i], steps);
        }

        return Reduce(current, 0, steps);
    }

    // A cast on either side can hide a weaker operator until we reach its unary operand.
    private static void Pending(SyntaxNode node, IFailureValue current, BinaryOperatorKind kind, IBinarySteps steps)
    {
        steps.Push(node, Reduce(current, Precedence(kind), steps), kind);
    }

    private static IFailureValue Reduce(IFailureValue current, int minimum, IBinarySteps steps)
    {
        while(steps.Top() is BinaryOperatorKind kind)
        {
            if(Precedence(kind) < minimum)
            {
                break;
            }

            current = steps.Combine(current);
        }

        return current;
    }

    private static IFailureValue And(BitwiseAndNode node, IBinarySteps steps)
    {
        var current = Shift(node.Left, steps);
        for(var i = 0; i < node.Shifts.Length; i = i + 1)
        {
            Pending(node, current, BinaryOperatorKind.BitwiseAnd, steps);
            current = Shift(node.Shifts[i], steps);
        }

        return current;
    }

    private static IFailureValue Shift(ShiftNode node, IBinarySteps steps)
    {
        var current = Sum(node.Left, steps);
        for(var i = 0; i < node.Group0.Length; i = i + 1)
        {
            var group = node.Group0[i];
            if(group.Operator is LeftShiftShiftOperatorNode left)
            {
                Check(left, left.First, left.Second, steps);
                Pending(node, current, BinaryOperatorKind.LeftShift, steps);
            }
            else if(group.Operator is RightShiftShiftOperatorNode right)
            {
                Check(right, right.First, right.Second, steps);
                Pending(node, current, BinaryOperatorKind.RightShift, steps);
            }
            else
            {
                return steps.InvalidChain();
            }

            current = Sum(group.Right, steps);
        }

        return current;
    }

    private static void Check(ShiftOperatorNode node, Token first, Token second, IBinarySteps steps)
    {
        if(first.Span.End != second.Span.Start)
        {
            steps.Separated(node, "Write '" + first.Lexeme + second.Lexeme + "' with nothing between the two brackets.");
        }
    }

    private static IFailureValue Sum(AdditiveNode node, IBinarySteps steps)
    {
        var current = Product(node.Left, steps);
        for(var i = 0; i < node.Group0.Length; i = i + 1)
        {
            var group = node.Group0[i];
            Pending(node, current, steps.Arithmetic(group.Operator), steps);
            current = Product(group.Right, steps);
        }

        return current;
    }

    private static IFailureValue Product(MultiplicativeNode node, IBinarySteps steps)
    {
        var current = Range(node.Left, steps);
        for(var i = 0; i < node.Group0.Length; i = i + 1)
        {
            var group = node.Group0[i];
            Pending(node, current, steps.Arithmetic(group.Operator), steps);
            current = Range(group.Right, steps);
        }

        return current;
    }

    private static IFailureValue Range(RangeNode node, IBinarySteps steps)
    {
        if(node is NonRangeRangeNode single)
        {
            return Unary(single.Operand, steps);
        }

        if(node is RangeExpressionRangeNode range)
        {
            return Bounds(range, steps);
        }

        return steps.InvalidChain();
    }

    private static IFailureValue Bounds(RangeExpressionRangeNode range, IBinarySteps steps)
    {
        IFailureValue? start = null;
        if(range.Start is UnaryNode first)
        {
            start = Unary(first, steps);
        }

        IFailureValue? end = null;
        if(range.End is UnaryNode last)
        {
            if(steps.Recover(last) is RecoveredInfix tail)
            {
                var value = steps.Range(range, start, steps.Unary(tail.Left));
                Pending(range, value, tail.Kind, steps);
                return Unary(tail.Right, steps);
            }

            end = steps.Unary(last);
        }

        return steps.Range(range, start, end);
    }

    private static IFailureValue Unary(UnaryNode node, IBinarySteps steps)
    {
        while(steps.Recover(node) is RecoveredInfix split)
        {
            Pending(node, steps.Unary(split.Left), split.Kind, steps);
            node = split.Right;
        }

        return steps.Unary(node);
    }
}
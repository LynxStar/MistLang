using Mist.Generated;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class AssignmentSyntaxFacts : IAssignmentSyntaxFacts
{
    public static readonly AssignmentSyntaxFacts Instance = new();

    public AssignmentSyntaxKind Kind(object node)
    {
        return node switch
        {
            VoidCoalescingNode => AssignmentSyntaxKind.VoidCoalescing,
            LogicalOrNode => AssignmentSyntaxKind.LogicalOr,
            LogicalAndNode => AssignmentSyntaxKind.LogicalAnd,
            EqualityNode => AssignmentSyntaxKind.Equality,
            RelationalComparisonRelationalNode => AssignmentSyntaxKind.Comparison,
            BitwiseOrNode => AssignmentSyntaxKind.BitwiseOr,
            BitwiseXorNode => AssignmentSyntaxKind.BitwiseXor,
            BitwiseAndNode => AssignmentSyntaxKind.BitwiseAnd,
            ShiftNode => AssignmentSyntaxKind.Shift,
            AdditiveNode => AssignmentSyntaxKind.Additive,
            MultiplicativeNode => AssignmentSyntaxKind.Multiplicative,
            NonRangeRangeNode => AssignmentSyntaxKind.NonRange,
            PostfixExpressionUnaryNode => AssignmentSyntaxKind.PostfixUnary,
            PostfixNode => AssignmentSyntaxKind.Postfix,
            ParenthesizedExpressionPrimaryNode => AssignmentSyntaxKind.Parenthesized,
            ExpressionNode expression when expression.AsAssignmentOrNull() is not null => AssignmentSyntaxKind.AssignmentExpression,
            AssignmentNode => AssignmentSyntaxKind.Assignment,
            _ => AssignmentSyntaxKind.Other,
        };
    }

    public int TailCount(object node)
    {
        return node switch
        {
            VoidCoalescingNode n => n.LogicalOrs.IsDefaultOrEmpty ? 0 : n.LogicalOrs.Length,
            LogicalOrNode n => n.LogicalAnds.IsDefaultOrEmpty ? 0 : n.LogicalAnds.Length,
            LogicalAndNode n => n.Equalitys.IsDefaultOrEmpty ? 0 : n.Equalitys.Length,
            EqualityNode n => n.Group0.IsDefaultOrEmpty ? 0 : n.Group0.Length,
            RelationalComparisonRelationalNode n => n.Group0.IsDefaultOrEmpty ? 0 : n.Group0.Length,
            BitwiseOrNode n => n.BitwiseXors.IsDefaultOrEmpty ? 0 : n.BitwiseXors.Length,
            BitwiseXorNode n => n.BitwiseAnds.IsDefaultOrEmpty ? 0 : n.BitwiseAnds.Length,
            BitwiseAndNode n => n.Shifts.IsDefaultOrEmpty ? 0 : n.Shifts.Length,
            ShiftNode n => n.Group0.IsDefaultOrEmpty ? 0 : n.Group0.Length,
            AdditiveNode n => n.Group0.IsDefaultOrEmpty ? 0 : n.Group0.Length,
            MultiplicativeNode n => n.Group0.IsDefaultOrEmpty ? 0 : n.Group0.Length,
            PostfixNode n => n.Suffix.IsDefaultOrEmpty ? 0 : n.Suffix.Length,
            AssignmentNode n => n.Group0 is null ? 0 : 1,
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };
    }

    public object Left(object node)
    {
        return node switch
        {
            VoidCoalescingNode n => n.Left,
            LogicalOrNode n => n.Left,
            LogicalAndNode n => n.Left,
            EqualityNode n => n.Left,
            RelationalComparisonRelationalNode n => n.Left,
            BitwiseOrNode n => n.Left,
            BitwiseXorNode n => n.Left,
            BitwiseAndNode n => n.Left,
            ShiftNode n => n.Left,
            AdditiveNode n => n.Left,
            MultiplicativeNode n => n.Left,
            NonRangeRangeNode n => n.Operand,
            PostfixExpressionUnaryNode n => n.Primary,
            PostfixNode n => n.Target,
            ParenthesizedExpressionPrimaryNode n => n.Inner,
            ExpressionNode n => n.AsAssignment(),
            AssignmentNode n => n.Target,
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };
    }

    public object Suffix(object node, int index)
    {
        return ((PostfixNode)node).Suffix[index];
    }
}
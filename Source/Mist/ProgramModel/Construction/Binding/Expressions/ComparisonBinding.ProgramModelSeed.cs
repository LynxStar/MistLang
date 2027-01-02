using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly struct ComparisonOperand
{
    public IFailureValue Value { get; }
    public bool RejectedTypeArguments { get; }

    public ComparisonOperand(IFailureValue value, bool rejectedTypeArguments)
    {
        Value = value;
        RejectedTypeArguments = rejectedTypeArguments;
    }
}

internal interface IComparisonTrial
{
    IFailureValue Value { get; }
    int Count { get; }

    int? RangeEnd(int index);
    bool EligibleDescriptor(int index);
    void Commit();
    void Discard();
}

internal interface IComparisonSteps
{
    IFailureValue BindBitwise(BitwiseOrNode node);
    IFailureValue BindIs(IsExpressionRelationalNode node);
    IFailureValue BindAs(AsExpressionRelationalNode node);
    IFailureValue Unresolved(RelationalNode node);
    BinaryOperatorKind Operator(string? lexeme);
    IFailureValue Binary(SyntaxNode node, IFailureValue left, BinaryOperatorKind kind, IFailureValue right);
    bool IsComparedLiteral(RelationalNode node);
    IEnumType? ProbeNeighbor(RelationalNode node);
    IEnumType? ComparedFlags(IFailureValue value);
    ComparisonOperand InComparisonTarget(RelationalNode node, IEnumType target);
    IMistType NonVoidPortion(IFailureValue value);
    bool PortionFailed(IMistType portion, IFailureValue value);
    ComparisonOperand InCoalescingTarget(LogicalOrNode node, IMistType target, bool failed);
    bool IsCoalescingLiteral(LogicalOrNode node);
    ComparisonOperand InCoalescingOperand(LogicalOrNode node, IMistType target, bool isOperand);
    IFailureValue Convert(IFailureValue value, IMistType target);
    bool ContainsVoid(IMistType resultType);
    IMistType Lift(IMistType portion);
    IFailureValue Coalesced(VoidCoalescingNode node, IFailureValue left, IFailureValue right, IMistType resultType);
    int AmbiguousArgumentCount(BitwiseOrNode node);
    IComparisonTrial WithholdBitwise(BitwiseOrNode node);
    void ReportRejectedArgument(BitwiseOrNode node, int index);
    IFailureValue Rejected(BitwiseOrNode node);
}

internal static class ComparisonBinding
{
    public static ComparisonOperand Coalesce(VoidCoalescingNode node, IComparisonSteps steps)
    {
        var left = LogicalOr(node.Left, steps);
        if(left.RejectedTypeArguments || node.LogicalOrs.IsDefaultOrEmpty)
        {
            return left;
        }

        foreach(var operand in node.LogicalOrs)
        {
            var portion = steps.NonVoidPortion(left.Value);
            var failed = steps.PortionFailed(portion, left.Value);
            var right = steps.InCoalescingTarget(operand, portion, failed);
            if(right.RejectedTypeArguments)
            {
                return right;
            }

            var resultType = portion;
            if(steps.ContainsVoid(right.Value.Type))
            {
                resultType = steps.Lift(portion);
            }

            left = new ComparisonOperand(steps.Coalesced(node, left.Value, right.Value, resultType), false);
        }

        return left;
    }

    public static ComparisonOperand CoalescingTarget(LogicalOrNode node, IMistType resultType, IComparisonSteps steps)
    {
        return steps.InCoalescingOperand(node, resultType, !steps.IsCoalescingLiteral(node));
    }

    public static ComparisonOperand CoalescingRight(LogicalOrNode node, IMistType resultType, IComparisonSteps steps)
    {
        var right = LogicalOr(node, steps);
        if(right.RejectedTypeArguments)
        {
            return right;
        }

        return new ComparisonOperand(steps.Convert(right.Value, resultType), false);
    }

    private static ComparisonOperand LogicalOr(LogicalOrNode node, IComparisonSteps steps)
    {
        var left = LogicalAnd(node.Left, steps);
        if(left.RejectedTypeArguments || node.LogicalAnds.IsDefaultOrEmpty)
        {
            return left;
        }

        foreach(var operand in node.LogicalAnds)
        {
            var right = LogicalAnd(operand, steps);
            if(right.RejectedTypeArguments)
            {
                return right;
            }

            left = new ComparisonOperand(steps.Binary(node, left.Value, BinaryOperatorKind.LogicalOr, right.Value), false);
        }

        return left;
    }

    private static ComparisonOperand LogicalAnd(LogicalAndNode node, IComparisonSteps steps)
    {
        var left = Equality(node.Left, steps);
        if(left.RejectedTypeArguments || node.Equalitys.IsDefaultOrEmpty)
        {
            return left;
        }

        foreach(var operand in node.Equalitys)
        {
            var right = Equality(operand, steps);
            if(right.RejectedTypeArguments)
            {
                return right;
            }

            left = new ComparisonOperand(steps.Binary(node, left.Value, BinaryOperatorKind.LogicalAnd, right.Value), false);
        }

        return left;
    }

    private static ComparisonOperand Equality(EqualityNode node, IComparisonSteps steps)
    {
        IEnumType? flags = null;
        if(!node.Group0.IsDefaultOrEmpty && steps.IsComparedLiteral(node.Left))
        {
            flags = steps.ProbeNeighbor(node.Group0[0].Right);
        }

        var left = Compared(node.Left, flags, steps);
        if(left.RejectedTypeArguments)
        {
            return left;
        }

        foreach(var group in node.Group0)
        {
            var kind = steps.Operator(group.Operator.Lexeme);
            flags = null;
            if(steps.IsComparedLiteral(group.Right))
            {
                flags = steps.ComparedFlags(left.Value);
            }

            var right = Compared(group.Right, flags, steps);
            if(right.RejectedTypeArguments)
            {
                return right;
            }

            left = new ComparisonOperand(steps.Binary(node, left.Value, kind, right.Value), false);
        }

        return left;
    }

    private static ComparisonOperand Compared(RelationalNode node, IEnumType? flags, IComparisonSteps steps)
    {
        if(flags is IEnumType target)
        {
            return steps.InComparisonTarget(node, target);
        }

        return Relational(node, steps);
    }

    public static ComparisonOperand Relational(RelationalNode node, IComparisonSteps steps)
    {
        if(node is IsExpressionRelationalNode test)
        {
            return new ComparisonOperand(steps.BindIs(test), false);
        }

        if(node is AsExpressionRelationalNode conversion)
        {
            return new ComparisonOperand(steps.BindAs(conversion), false);
        }

        if(node is RelationalComparisonRelationalNode comparison)
        {
            var left = ComparisonInput(comparison.Left, steps);
            if(left.RejectedTypeArguments)
            {
                return left;
            }

            foreach(var group in comparison.Group0)
            {
                var kind = steps.Operator(group.Operator.Lexeme);
                var right = ComparisonInput(group.Right, steps);
                if(right.RejectedTypeArguments)
                {
                    return right;
                }

                left = new ComparisonOperand(steps.Binary(node, left.Value, kind, right.Value), false);
            }

            return left;
        }

        return new ComparisonOperand(steps.Unresolved(node), false);
    }

    private static ComparisonOperand ComparisonInput(BitwiseOrNode node, IComparisonSteps steps)
    {
        var count = steps.AmbiguousArgumentCount(node);
        if(count == 0)
        {
            return new ComparisonOperand(steps.BindBitwise(node), false);
        }

        var trial = steps.WithholdBitwise(node);
        if(!RejectsTypeArguments(trial, node.Span.End))
        {
            trial.Commit();
            return new ComparisonOperand(trial.Value, false);
        }

        trial.Discard();
        for(var index = 0; index < count; index++)
        {
            steps.ReportRejectedArgument(node, index);
        }

        return new ComparisonOperand(steps.Rejected(node), true);
    }

    public static bool RejectsTypeArguments(IComparisonTrial trial, int operandEnd)
    {
        return trial.Count == 1 && trial.RangeEnd(0) is int end && end == operandEnd && trial.EligibleDescriptor(0);
    }
}
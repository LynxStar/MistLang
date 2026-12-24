using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private static Expression BindBitwiseOr(BitwiseOrNode node, BindingContext ctx, BuilderContext context)
    {
        var left = BindBitwiseXor(node.Left, ctx, context);
        foreach(var right in node.BitwiseXors)
        {
            left = MakeBinary(node, left, BinaryOperatorKind.BitwiseOr, BindBitwiseXor(right, ctx, context), ctx, context);
        }

        return left;
    }

    internal static Expression BindBitwiseXor(BitwiseXorNode node, BindingContext ctx, BuilderContext context)
    {
        var left = BindBitwiseAnd(node.Left, ctx, context);
        foreach(var right in node.BitwiseAnds)
        {
            left = MakeBinary(node, left, BinaryOperatorKind.ExclusiveOr, BindBitwiseAnd(right, ctx, context), ctx, context);
        }

        return left;
    }

    private static Expression BindBitwiseAnd(BitwiseAndNode node, BindingContext ctx, BuilderContext context)
    {
        var left = BindShift(node.Left, ctx, context);
        foreach(var right in node.Shifts)
        {
            left = MakeBinary(node, left, BinaryOperatorKind.BitwiseAnd, BindShift(right, ctx, context), ctx, context);
        }

        return left;
    }

    private static Expression BindShift(ShiftNode node, BindingContext ctx, BuilderContext context)
    {
        var left = BindAdditive(node.Left, ctx, context);
        foreach(var group in node.Group0)
        {
            var (first, second, kind) = group.Operator switch
            {
                LeftShiftShiftOperatorNode shift => (shift.First, shift.Second, BinaryOperatorKind.LeftShift),
                RightShiftShiftOperatorNode shift => (shift.First, shift.Second, BinaryOperatorKind.RightShift),
                _ => throw new InvalidOperationException(),
            };
            if(first.Span.End != second.Span.Start)
            {
                context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseError, group.Operator, null, new TextValue($"Write '{first.Lexeme}{second.Lexeme}' with nothing between the two brackets."));
            }

            left = MakeBinary(node, left, kind, BindAdditive(group.Right, ctx, context), ctx, context);
        }

        return left;
    }
}
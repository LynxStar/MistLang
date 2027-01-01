using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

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
        var chain = new BinaryChain(ctx, context);
        chain.Read(node.Left);
        foreach(var right in node.BitwiseAnds)
        {
            chain.Operator(node, BinaryOperatorKind.ExclusiveOr);
            chain.Read(right);
        }

        return chain.Finish();
    }

    private static Expression FlagOperand(Expression operand, BindingContext ctx, BuilderContext context)
    {
        return operand is UnresolvedExpression { Node: IdentifierExpressionPrimaryNode { Name.Lexeme: var name } node }
            && ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node, context.Diagnostics)) is EnumMemberResult { DeclaringType: var type }
            ? PostfixBinder.BindMemberAccess(node, new TypeReferenceExpression(node, type), name, ctx, context) : operand;
    }

    internal static int Precedence(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.ExclusiveOr => 1,
            BinaryOperatorKind.BitwiseAnd => 2,
            BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift => 3,
            BinaryOperatorKind.Add or BinaryOperatorKind.Subtract => 4,
            BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo => 5,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    // A cast can hide a binary operator on either side of any tighter operator, so reduce only
    // once the next operator (including one recovered from a cast) is known.
    private struct BinaryChain(BindingContext ctx, BuilderContext context)
    {
        private Stack<(SyntaxNode Node, Expression Left, BinaryOperatorKind Kind)>? pending;
        private Expression current = null!;

        public Expression Finish()
        {
            Reduce(0);
            return current;
        }

        public void Operator(SyntaxNode node, BinaryOperatorKind kind)
        {
            Reduce(Precedence(kind));
            (pending ??= new()).Push((node, current, kind));
        }

        private void Reduce(int minimum)
        {
            while(pending is not null && pending.TryPeek(out var top) && Precedence(top.Kind) >= minimum)
            {
                _ = pending.Pop();
                current = MakeBinary(top.Node, top.Left, top.Kind, current, ctx, context);
            }
        }

        public void Read(BitwiseAndNode node)
        {
            Read(node.Left);
            foreach(var right in node.Shifts)
            {
                Operator(node, BinaryOperatorKind.BitwiseAnd);
                Read(right);
            }
        }

        private void Read(ShiftNode node)
        {
            Read(node.Left);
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

                Operator(node, kind);
                Read(group.Right);
            }
        }

        private void Read(AdditiveNode node)
        {
            Read(node.Left);
            foreach(var group in node.Group0)
            {
                Operator(node, MapOperator(group.Operator.Lexeme));
                Read(group.Right);
            }
        }

        private void Read(MultiplicativeNode node)
        {
            Read(node.Left);
            foreach(var group in node.Group0)
            {
                Operator(node, MapOperator(group.Operator.Lexeme));
                Read(group.Right);
            }
        }

        private void Read(RangeNode node)
        {
            if(node is NonRangeRangeNode operand)
            {
                Read(operand.Operand);
                return;
            }

            var range = (RangeExpressionRangeNode)node;
            Expression? start = null;
            if(range.Start is { } first)
            {
                Read(first);
                start = current;
            }

            var split = range.End is { } last ? ParenthesizedValue.Split(last, (ctx, context)) : null;
            var end = (split?.Left ?? range.End) is { } endNode ? BindUnary(endNode, ctx, context) : null;
            current = new RangeExpression(range, start, end, context.Resolver.LookupWellKnown(WellKnownTypes.Range));
            if(split is { } tail)
            {
                Operator(node, tail.Kind);
                Read(tail.Right);
            }
        }

        private void Read(UnaryNode unary)
        {
            while(ParenthesizedValue.Split(unary, (ctx, context)) is { } split)
            {
                current = BindUnary(split.Left, ctx, context);
                Operator(unary, split.Kind);
                unary = split.Right;
            }

            current = BindUnary(unary, ctx, context);
        }
    }
}
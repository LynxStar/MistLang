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
        return (Expression)BinaryReduction.Or(node, new BinaryChainSteps(ctx, context));
    }

    internal static Expression BindBitwiseXor(BitwiseXorNode node, BindingContext ctx, BuilderContext context)
    {
        return (Expression)BinaryReduction.Xor(node, new BinaryChainSteps(ctx, context));
    }

    private static Expression FlagOperand(Expression operand, BindingContext ctx, BuilderContext context)
    {
        return (Expression)BinaryReduction.Flag(operand is UnresolvedExpression, operand.Node, operand, new BinaryChainSteps(ctx, context));
    }

    internal static int Precedence(BinaryOperatorKind kind)
    {
        var precedence = BinaryReduction.Precedence(kind);
        return precedence == 0 ? throw new ArgumentOutOfRangeException(nameof(kind)) : precedence;
    }

    private sealed class BinaryChainSteps(BindingContext ctx, BuilderContext context) : IBinarySteps, IValueLookup
    {
        private Stack<(SyntaxNode Node, IFailureValue Left, BinaryOperatorKind Kind)>? pending;

        public BinaryOperatorKind? Top()
        {
            return pending is not null && pending.TryPeek(out var top) ? top.Kind : null;
        }

        public void Push(SyntaxNode node, IFailureValue left, BinaryOperatorKind kind)
        {
            (pending ??= new()).Push((node, left, kind));
        }

        public IFailureValue Combine(IFailureValue right)
        {
            var top = pending!.Pop();
            return Binary(top.Node, top.Left, top.Kind, right);
        }

        public IFailureValue Binary(SyntaxNode node, IFailureValue left, BinaryOperatorKind kind, IFailureValue right)
        {
            return MakeBinary(node, (Expression)left, kind, (Expression)right, ctx, context);
        }

        public IFailureValue Unary(UnaryNode node)
        {
            return BindUnary(node, ctx, context);
        }

        public IFailureValue Range(RangeExpressionRangeNode node, IFailureValue? start, IFailureValue? end)
        {
            return new RangeExpression(node, (Expression?)start, (Expression?)end, context.Resolver.LookupWellKnown(WellKnownTypes.Range));
        }

        public BinaryOperatorKind Arithmetic(Token token)
        {
            return MapOperator(token.Lexeme);
        }

        public void Separated(ShiftOperatorNode node, string message)
        {
            context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseError, node, null, new TextValue(message));
        }

        public RecoveredInfix? Recover(UnaryNode node)
        {
            return ValueRecovery.Split(node, ParenthesizedValue.Syntax, this);
        }

        public bool IsType(TypeReferenceNode type)
        {
            return ParenthesizedValue.IsType(type, ctx, context);
        }

        public IFailureValue? EnumMember(IdentifierExpressionPrimaryNode node)
        {
            var name = node.Name.Lexeme;
            return ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node, context.Diagnostics)) is EnumMemberResult result
                ? PostfixBinder.BindMemberAccess(node, new TypeReferenceExpression(node, result.DeclaringType), name, ctx, context) : null;
        }

        public IFailureValue InvalidChain()
        {
            throw new InvalidOperationException();
        }
    }
}
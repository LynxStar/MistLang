using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal class CompoundLiteralSite(SyntaxNode node) : ICompoundLiteralSite
{
    protected SyntaxNode Node { get; } = node;

    public ICompoundUpdateFacts Facts => CompoundUpdateFacts.Instance;

    public object? BoxOne(IMistType type)
    {
        return IntegralConstant.Box(1, type);
    }

    public IFailureValue Literal(object value, IMistType type)
    {
        return new LiteralExpression(Node, value, type);
    }
}

internal sealed class CompoundUpdateSite(
    SyntaxNode node, BindingContext ctx, BuilderContext context, IncrementForm form,
    VoidCoalescingNode? targetNode, ExpressionNode? valueNode) : CompoundLiteralSite(node), ICompoundUpdateSite
{
    public IAssignmentSyntaxFacts Syntax => AssignmentSyntaxFacts.Instance;

    public IAssignmentTargetFacts Targets => AssignmentTargetFacts.Instance;

    public IMistType ErrorType => Model.Types.ErrorType.Instance;

    public bool RejectedTypeArguments { get; private set; }

    public bool GuardsRemainder { get; private set; }

    public IFailureValue BindTarget(object? access)
    {
        using(ctx.PushWriteTarget((SyntaxNode?)access, StorageAccess.ReadWrite))
        using(ctx.PushTargetType(null))
        {
            var target = OperatorBinder.BindVoidCoalescing(targetNode!, ctx, context, out var rejected);
            RejectedTypeArguments = rejected;
            return target;
        }
    }

    public IFailureValue BindValue(IMistType target, bool failed)
    {
        using(ctx.PushTargetType(target, failed))
        {
            return ExpressionBinder.BindExpression(valueNode!, ctx, context);
        }
    }

    public BinaryOperatorKind MapOperator(string lexeme)
    {
        return OperatorBinder.MapOperator(lexeme);
    }

    public IFailureValue FallbackOne()
    {
        return LiteralBinder.BindIntegerLiteral(Node, "1", context);
    }

    public IFailureValue Binary(IFailureValue read, BinaryOperatorKind op, IFailureValue value)
    {
        var operation = OperatorBinder.MakeBinary(Node, (Expression)read, op, (Expression)value, ctx, context, out var verdict);
        GuardsRemainder = verdict == ArithmeticProof.Verdict.SafeGuardedRemainder;
        return operation;
    }

    public IFailureValue Project(IFailureValue target, IFailureValue? read, BinaryOperatorKind op,
        IFailureValue value, IMistType resultType, IFailureValue? binary, bool guarded)
    {
        var selected = (BinaryExpression?)binary;
        return new CompoundAssignmentExpression(Node, (Expression)target, op, (Expression)value, target.Type, selected?.Operator, form)
        {
            TargetRead = (Expression)(read ?? target),
            ResultType = resultType,
            OperatorClosing = selected?.OperatorClosing ?? TypeSubstitution.Empty,
            ParameterTypes = selected?.ParameterTypes,
            AmbiguousOperators = selected?.AmbiguousOperators ?? [],
            GuardsRemainder = guarded,
        };
    }
}
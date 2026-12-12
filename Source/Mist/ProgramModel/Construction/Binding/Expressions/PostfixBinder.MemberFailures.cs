using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PostfixBinder
{
    internal static Expression BindMemberAccess(
        SyntaxNode node, Expression receiver, string memberName, BindingContext ctx, BuilderContext context)
    {
        return RetainReceiverFailure(receiver, context.Diagnostics,
            () => BindMemberAccessCore(node, receiver, memberName, ctx, context));
    }

    private static Expression BindConditionalAccess(
        SyntaxNode node, Expression receiver, string memberName, BindingContext ctx, BuilderContext context)
    {
        return RetainReceiverFailure(receiver, context.Diagnostics,
            () => BindConditionalAccessCore(node, receiver, memberName, ctx, context));
    }

    private static Expression RetainReceiverFailure(
        Expression receiver, DiagnosticBag diagnostics, Func<Expression> bind, IReadOnlyList<Expression>? arguments = null)
    {
        if(!FailureDependency.NeedsAnalysis(receiver))
        {
            return bind();
        }

        Expression? result = null;
        var pending = diagnostics.Withhold(() => result = bind());
        if(pending.Occurrences is [var diagnostic])
        {
            pending.Discard();
            return new ErrorExpression(result!.Node, [receiver, .. arguments ?? []], diagnostic, fallbackInputs: [receiver]);
        }

        pending.Commit();
        return result!;
    }
}
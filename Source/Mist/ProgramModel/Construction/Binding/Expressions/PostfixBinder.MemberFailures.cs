using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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

    /// <summary>
    /// Whether a receiver closed with <c>unknown</c> hides the field or property found on it in the
    /// direction this site uses it, reporting so where it does.
    /// </summary>
    private static bool HiddenOn(
        ConstructedType? constructed, LookupResult found, StorageAccess access, SyntaxNode node, BuilderContext context)
    {
        if(constructed is null
            || found is not (FieldResult or PropertyResult)
            || !UnknownViews.IsClosedWithUnknown(constructed)
            || UnknownViews.Hidden(found, access, constructed, context) is not { } hidden)
        {
            return false;
        }

        UnknownViews.Report(hidden, constructed, node, context);
        return true;
    }
}
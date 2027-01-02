using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using Withheld = Mist.Common.Diagnostics.Withheld;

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
        return (Expression)MemberFailures.Retain(receiver, bind, arguments, new ReceiverFailureSteps(diagnostics));
    }

    private static bool HiddenOn(
        ConstructedType? constructed, LookupResult found, StorageAccess access, SyntaxNode node, BuilderContext context)
    {
        return MemberFailures.Hides(constructed, found, new HiddenMemberSteps(access, node, context));
    }

    private sealed class ReceiverFailureSteps(DiagnosticBag diagnostics) : IReceiverFailureSteps
    {
        public bool NeedsAnalysis(IFailureValue receiver)
        {
            return FailureDependency.NeedsAnalysis((Expression)receiver);
        }

        public IWithheldBinding Withhold(Func<IFailureValue> bind)
        {
            IFailureValue? result = null;
            var pending = diagnostics.Withhold(() => result = bind());
            return new WithheldBinding((Expression)result!, pending);
        }

        public IFailureValue Deferred(IWithheldBinding withheld, IReadOnlyList<IFailureValue> children, IFailureValue fallback)
        {
            var binding = (WithheldBinding)withheld;
            return new ErrorExpression(
                binding.Bound.Node, [.. children.Cast<Expression>()], binding.Pending.Occurrences[0], fallbackInputs: [(Expression)fallback]);
        }
    }

    private sealed class WithheldBinding(Expression bound, Withheld pending) : IWithheldBinding
    {
        public Expression Bound => bound;

        public Withheld Pending => pending;

        public IFailureValue Value => bound;

        public int Count => pending.Occurrences.Length;

        public void Commit()
        {
            pending.Commit();
        }

        public void Discard()
        {
            pending.Discard();
        }
    }

    private class HiddenMemberSteps(StorageAccess access, SyntaxNode node, BuilderContext context) : IHiddenMemberSteps
    {
        protected SyntaxNode Node { get; } = node;

        protected BuilderContext Context { get; } = context;

        public bool IsClosedWithUnknown(IConstructedType owner)
        {
            return UnknownViews.IsClosedWithUnknown(owner);
        }

        public HiddenMember? Hidden(LookupResult found, IConstructedType owner)
        {
            return UnknownViews.Hidden(found, access, (ConstructedType)owner, Context);
        }

        public void ReportHidden(HiddenMember hidden, IConstructedType owner)
        {
            UnknownViews.Report(hidden, owner, Node, Context);
        }
    }
}
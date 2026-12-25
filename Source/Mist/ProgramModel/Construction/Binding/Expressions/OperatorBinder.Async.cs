using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    /// <summary>
    /// The block is an ASYNC context of its own: it produces the task, so a call inside it yields a
    /// task rather than being awaited, exactly as inside an async method.
    /// </summary>
    private static Expression BindAsyncBlock(
        UnaryNode node, BlockNode bodyNode, bool isValueTask, BindingContext ctx, BuilderContext context)
    {
        var body = new Block(bodyNode);
        var target = ctx.TargetType;
        var enclosingIsAsync = ctx.IsAsyncContext;
        var enclosingReturn = ctx.ReturnType;
        var enclosingExitCode = ctx.ExitCodeType;
        ctx.IsAsyncContext = true;
        ctx.ReturnType = null;
        ctx.ExitCodeType = null;

        try
        {
            BodyBinder.BindNestedBlock(body, ctx.Scope, ctx, context, returnType: null);
        }
        finally
        {
            ctx.IsAsyncContext = enclosingIsAsync;
            ctx.ReturnType = enclosingReturn;
            ctx.ExitCodeType = enclosingExitCode;
        }

        var produced = LambdaBinder.InferredReturnType(body, node, context, ctx.Scope)
            ?? context.Resolver.LookupWellKnown(WellKnownTypes.Void);

        var kind = isValueTask ? WellKnownTypes.ValueTaskGeneric : WellKnownTypes.TaskGeneric;

        var task = context.Resolver.ConstructTask(kind, produced);
        return new AsyncBlockExpression(node, body, task, isValueTask) { IsTargetTyped = Gives(target, task) };
    }

    private static bool Gives(IMistType? target, IMistType task)
    {
        return target is not null && (ReferenceEquals(target, task) || ConversionRelation.IsIdentity(target, task));
    }

    /// <summary>
    /// An operand of <c>await</c> or of the <c>async</c> functor: bound with no target, since both say
    /// what to do with a TASK and a position expecting the result would push that result down as the
    /// operand's own target, which is the one type it is not.
    /// <para>
    /// An auto-drop the sync context inserted is then UNDONE rather than stacked. Both operators ask
    /// for the task, so `await f()` drops what f produces rather than the value already unwrapped from
    /// it, and `async f()` yields that task rather than lifting the unwrapped value back into a new one.
    /// </para>
    /// </summary>
    private static Expression Suppressed(UnaryNode operandNode, BindingContext ctx, BuilderContext context)
    {
        Expression operand;
        using(ctx.PushTargetType(null))
        {
            operand = BindUnary(operandNode, ctx, context);
        }

        return operand is InvocationExpression { IsImplicit: true } inserted && TaskResult.Dropped(inserted) is { } task
            ? task
            : operand;
    }
}
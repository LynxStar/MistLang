using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PostfixBinder
{
    /// <summary>
    /// Invoking a VALUE rather than a method group, which resolves no member and chooses no overload:
    /// the receiver's function shape states what the call takes and produces, including the closed
    /// Invoke signature of a nominal CLR delegate. The receiver retains its declared type for emission.
    /// </summary>
    private static Expression BindFunctionInvocation(
        SyntaxNode node,
        Expression receiver,
        ArgumentListNode? arguments,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<SlotCapture> captures)
    {
        var present = receiver is MemberAccessExpression { IsConditional: true } access ? access.PresentType : null;
        var callee = present ?? receiver.Type;
        if(receiver is TypeReferenceExpression || DelegateShape.Of(callee) is not { } function)
        {
            TypeResolution? failedTarget = receiver.Type is ErrorType && PriorFailure.Of(receiver)
                ? new TypeResolution(receiver.Type, IsFailed: true)
                : null;
            var untargeted = ArgumentBinder.BindTargeted(arguments, targets: null, ctx, context, fallbackTarget: failedTarget).Arguments;

            return RetainReceiverFailure(receiver, context.Diagnostics, () => Callability.Refuses(receiver, node, context)
                ? new ErrorExpression(node, [receiver, .. untargeted])
                : new InvocationExpression(node, receiver, untargeted, receiver.Type, null, parameterTypes: null) { Captures = captures }, untargeted);
        }

        var targetFailures = PriorFailure.Of(receiver)
            ? function.ParameterTypes.Select(type => PriorFailure.InTypeSlot(type, enclosingTypeFailed: true)).ToArray()
            : null;
        var (bound, writtenRef, emptySpreads) = ArgumentBinder.BindTargeted(
            arguments, function.ParameterTypes, ctx, context, targetFailures: targetFailures);

        if(bound.Count != function.ParameterTypes.Count)
        {
            return RetainReceiverFailure(receiver, context.Diagnostics, () =>
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.FunctionCallArityMismatch, node, null, DiagnosticSnapshot.Type(function, function.Name), new QuantityValue(function.ParameterTypes.Count), new QuantityValue(bound.Count));
                return new ErrorExpression(node, [receiver, .. bound]);
            }, bound);
        }

        var invoke = DelegateShape.InvokeOf(callee);
        var converted = ImplicitConversions.AtParameters(bound, invoke, function.ParameterTypes, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        var returnType = ClrInboundLifting.Close(
            invoke?.Modifiers ?? default, function.ReturnType,
            context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);
        var yieldsTask = TaskResult.IsTask(TaskResult.Unaliased(returnType));
        if(present is not null)
        {
            returnType = OptionalLifting.Lift(returnType, context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);
        }

        var invocation = new InvocationExpression(node, receiver, converted, returnType, null, function.ParameterTypes)
        {
            InvokeMethod = invoke,
            Captures = captures,
            WrittenRef = writtenRef,
            EmptySpreads = emptySpreads,
        };
        return yieldsTask ? AutoDrop(invocation, ctx, context) : invocation;
    }
}
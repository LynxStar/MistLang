using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PostfixBinder
{
    private static Expression BindFunctionInvocation(
        SyntaxNode node,
        Expression receiver,
        ArgumentListNode? arguments,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<SlotCapture> captures)
    {
        var callee = new Callability.Callee(receiver, ctx.Scope, context);
        return (Expression)FunctionInvocations.Bind(
            callee, callee, new FunctionInvocationSteps(node, receiver, arguments, ctx, context, captures));
    }

    private sealed class CallArguments(ArgumentBinder.BoundArguments bound) : IFunctionArguments
    {
        public ArgumentBinder.BoundArguments Bound => bound;

        public int Count => bound.Arguments.Count;
    }

    private sealed class FunctionInvocationSteps(
        SyntaxNode node,
        Expression receiver,
        ArgumentListNode? written,
        BindingContext ctx,
        BuilderContext context,
        IReadOnlyList<SlotCapture> captures) : IFunctionInvocationSteps
    {
        private TypeInterner Interner => context.ProgramModel.TypeInterner;

        private IMistType Void => context.Resolver.LookupWellKnown(WellKnownTypes.Void);

        public IMistType Error => ErrorType.Instance;

        public bool HoldsError(IMistType slot)
        {
            return PriorFailure.InTypeSlot(slot, enclosingTypeFailed: true);
        }

        public IFunctionArguments BindUntargeted(TypeResolution? fallback)
        {
            return new CallArguments(ArgumentBinder.BindTargeted(written, targets: null, ctx, context, fallbackTarget: fallback));
        }

        public IFunctionArguments BindTargeted(IReadOnlyList<IMistType> targets, IReadOnlyList<bool>? failures)
        {
            return new CallArguments(ArgumentBinder.BindTargeted(written, targets, ctx, context, targetFailures: failures));
        }

        public IFailureValue Retain(IFunctionArguments arguments, Func<IFailureValue> bind)
        {
            return RetainReceiverFailure(receiver, context.Diagnostics, () => (Expression)bind(), Values(arguments));
        }

        public void Refuse(CallRefusal refusal)
        {
            if(refusal.Name is not { } name)
            {
                context.Diagnostics.ReportAtNodeTyped(
                    ProgramModelDiagnostics.ValueNotCallable, node, null, DiagnosticSnapshot.Type(refusal.Type));
                return;
            }

            var namespaces = refusal.Offering.Count == 0 ? null
                : new SequenceValue(SlotKind.Name, [.. refusal.Offering.Select(offering => (SlotValue)new NameValue(offering))], ItemPrefix: "'", ItemSuffix: "'");
            context.Diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.NotCallable, node, null,
                new NameValue(name), DiagnosticSnapshot.Type(refusal.Type), new OptionalValue(SlotKind.Sequence, namespaces));
        }

        public void RefuseArity(IFunctionType function, int count)
        {
            context.Diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.FunctionCallArityMismatch, node, null,
                DiagnosticSnapshot.Type(function), new QuantityValue(function.ParameterTypes.Count), new QuantityValue(count));
        }

        public IFailureValue Failed(IFunctionArguments arguments)
        {
            return new ErrorExpression(node, [receiver, .. Values(arguments)]);
        }

        public IFailureValue Open(IFunctionArguments arguments)
        {
            return new InvocationExpression(node, receiver, Values(arguments), receiver.Type, null, parameterTypes: null) { Captures = captures };
        }

        public IMethod? InvokeOf(IMistType called)
        {
            return DelegateShape.InvokeOf(called);
        }

        public IReadOnlyList<IFailureValue> Convert(IFunctionArguments arguments, IMethod? invoke, IReadOnlyList<IMistType> targets)
        {
            return ImplicitConversions.AtParameters(Values(arguments), (Method?)invoke, targets, Interner, (ctx.Scope, context));
        }

        public IMistType CloseResult(IMethod? invoke, IMistType declared)
        {
            return ClrInboundLifting.Close(invoke?.Modifiers ?? default, declared, Void, Interner);
        }

        public bool IsTask(IMistType result)
        {
            return TaskResult.IsTask(TaskResult.Unaliased(result));
        }

        public IMistType Lift(IMistType result)
        {
            return OptionalLifting.Lift(result, Void, Interner);
        }

        public IFailureValue Invoke(
            IFunctionArguments arguments, IReadOnlyList<IFailureValue> converted, IMistType result, IReadOnlyList<IMistType> targets, IMethod? invoke)
        {
            var bound = ((CallArguments)arguments).Bound;
            return new InvocationExpression(node, receiver, (IReadOnlyList<Expression>)converted, result, null, targets)
            {
                InvokeMethod = (Method?)invoke,
                Captures = captures,
                WrittenRef = bound.WrittenRef,
                EmptySpreads = bound.EmptySpreads,
            };
        }

        public IFailureValue AutoDrop(IFailureValue invocation)
        {
            return PostfixBinder.AutoDrop((InvocationExpression)invocation, ctx, context);
        }

        private static IReadOnlyList<Expression> Values(IFunctionArguments arguments)
        {
            return ((CallArguments)arguments).Bound.Arguments;
        }
    }
}
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private sealed class AsyncSteps(BindingContext ctx, BuilderContext context) : IAsyncOperandSteps
    {
        public IMistType? Target()
        {
            return ctx.TargetType;
        }

        public object BindBody(BlockNode body, bool isAsync, IMistType? returnType, IMistType? exitCode)
        {
            var bound = new Block(body);
            var enclosingIsAsync = ctx.IsAsyncContext;
            var enclosingReturn = ctx.ReturnType;
            var enclosingExitCode = ctx.ExitCodeType;
            try
            {
                ctx.IsAsyncContext = isAsync;
                ctx.ReturnType = returnType;
                ctx.ExitCodeType = exitCode;
                BodyBinder.BindNestedBlock(bound, ctx.Scope, ctx, context, returnType);
                return bound;
            }
            finally
            {
                ctx.IsAsyncContext = enclosingIsAsync;
                ctx.ReturnType = enclosingReturn;
                ctx.ExitCodeType = enclosingExitCode;
            }
        }

        public IMistType? Infer(object body, UnaryNode node)
        {
            return LambdaBinder.InferredReturnType((Block)body, node, context, ctx.Scope);
        }

        public IMistType VoidType()
        {
            return context.Resolver.LookupWellKnown(WellKnownTypes.Void);
        }

        public IMistType Construct(IMistType result, bool valueTask)
        {
            return context.Resolver.ConstructTask(valueTask ? WellKnownTypes.ValueTaskGeneric : WellKnownTypes.TaskGeneric, result);
        }

        public bool Identity(IMistType target, IMistType task)
        {
            return ConversionRelation.IsIdentity(target, task);
        }

        public IFailureValue MakeBlock(UnaryNode node, object body, IMistType task, bool valueTask, bool targeted)
        {
            return new AsyncBlockExpression(node, (Block)body, task, valueTask) { IsTargetTyped = targeted };
        }

        public IFailureValue BindInput(UnaryNode node, IMistType? target)
        {
            using var frame = ctx.PushTargetType(target);
            return BindUnary(node, ctx, context);
        }

        public bool ImplicitInvocation(IFailureValue value)
        {
            return value is InvocationExpression { IsImplicit: true };
        }

        public IFailureValue? Dropped(IFailureValue value)
        {
            return TaskResult.Dropped((Expression)value);
        }

        public IMistType Unaliased(IMistType type)
        {
            return TaskResult.Unaliased(type);
        }

        public bool IsTask(IMistType type)
        {
            return TaskResult.IsTask(type);
        }

        public IMistType? OptionalInner(IMistType type)
        {
            return OptionalUnion.InnerType(type);
        }

        public IMistType LiftOptional(IMistType type)
        {
            return OptionalLifting.Lift(type, VoidType(), context.ProgramModel.TypeInterner);
        }

        public IFailureValue MakeFunctor(UnaryNode node, IFailureValue value, IMistType task, bool lift, bool targeted)
        {
            return new AsyncExpression(node, (Expression)value, task, lift) { IsTargetTyped = targeted };
        }

        public IFailureValue BindDrop(UnaryNode node, IFailureValue value, bool isImplicit)
        {
            return PostfixBinder.BindDrop(node, (Expression)value, isImplicit, ctx, context);
        }

        public bool Failed(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public bool NeedsAnalysis(IFailureValue value)
        {
            return FailureDependency.NeedsAnalysis((Expression)value);
        }

        public IFailureValue Error(UnaryNode node, IFailureValue value)
        {
            return new ErrorExpression(node, [(Expression)value]);
        }

        public IFailureValue DeferredError(UnaryNode node, IFailureValue value)
        {
            var pending = context.Diagnostics.Withhold(() => Report(node, value));
            var diagnostic = pending.Occurrences.Single();
            pending.Discard();
            return new ErrorExpression(node, [(Expression)value], diagnostic);
        }

        public void Report(UnaryNode node, IFailureValue value)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AwaitOfNonTask, node, null, DiagnosticSnapshot.Type(value.Type));
        }

        public IFailureValue Unresolved(UnaryNode node)
        {
            return new UnresolvedExpression(node);
        }
    }
}
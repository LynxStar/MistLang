using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private static Expression BindCast(CastExpressionUnaryNode cast, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ExplicitCastBinding.Bind(cast, new CastSteps(ctx, context));
    }

    private sealed class CastSteps(BindingContext ctx, BuilderContext context) : IExplicitCastSteps
    {
        private readonly SlotValueBinder values = new(ctx, context);
        private TupleArgumentConversion.Trials trials;

        public bool IsFlagsLiteral(PostfixNode written)
        {
            return FlagsBinder.IsLiteral(written);
        }

        public IMistType Resolve(TypeReferenceNode written)
        {
            return context.Resolver.Resolve(written, ctx.Scope, values);
        }

        public IMistType? FlagsTarget(IMistType target)
        {
            return Binding.FlagsTarget.Enum(target, context.ProgramModel.TypeInterner);
        }

        public TupleLiteralExpressionPrimaryNode? TupleOperand(UnaryNode written)
        {
            return ArgumentBinder.TupleOperand(written);
        }

        public IFailureValue BindTuple(TupleLiteralExpressionPrimaryNode written, IMistType? target)
        {
            using var frame = ctx.PushTargetType(target);
            return ArgumentBinder.BindUnsettledTuple(written, ctx, context);
        }

        public IFailureValue BindUnary(UnaryNode written, IMistType? target)
        {
            using var frame = ctx.PushTargetType(target);
            return OperatorBinder.BindUnary(written, ctx, context);
        }

        public IFailureValue? Regex(IFailureValue operand, IMistType target)
        {
            return LiteralBinder.AsRegexLiteral((Expression)operand, target);
        }

        public bool IsTuple(IFailureValue operand)
        {
            return operand is TupleLiteralExpression;
        }

        public bool IsDeferred(IFailureValue operand)
        {
            return TupleArgumentConversion.IsDeferred((Expression)operand);
        }

        public void DeferredTrials()
        {
            trials = ArgumentBinder.TupleTrials(ctx, context);
        }

        public void TaskTrials()
        {
            trials = new(null, null, context.Resolver.ConstructTask);
        }

        public bool TupleTarget(IFailureValue operand, IMistType target)
        {
            return TupleArgumentConversion.Target((TupleLiteralExpression)operand, target, context.ProgramModel.TypeInterner, trials) is not null;
        }

        public IFailureValue SettleTuple(IFailureValue operand, IMistType? target)
        {
            return LiteralBinder.SettleTuple((TupleLiteralExpression)operand, target, ctx, context);
        }

        public IFailureValue SettleTupleValue(IFailureValue operand, IMistType target)
        {
            return LiteralBinder.SettleTupleValue((TupleLiteralExpression)operand, target, ctx, context);
        }

        public IFailureValue ConvertTuple(IFailureValue operand, IMistType target)
        {
            return ImplicitConversions.AtTupleElements((TupleLiteralExpression)operand, target, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        }

        public IReadOnlyList<ICastCandidate> Best(IFailureValue operand, IMistType target)
        {
            return CastOperatorSelection.Best((Expression)operand, target, context.ProgramModel.TypeInterner, trials);
        }

        public void MarkCalled(ICastCandidate selected)
        {
            ((ConversionFunction)selected).Operator.IsCalled = true;
        }

        public void RecordClosing(ICastCandidate selected, CastExpressionUnaryNode node)
        {
            var function = (ConversionFunction)selected;
            context.ProgramModel.ConstructorConstraintClosures.RecordCallable(function.Operator, function.Closing, node, ctx.Scope);
        }

        public IFailureValue Convert(IFailureValue operand, IMistType target)
        {
            return ImplicitConversions.At((Expression)operand, target, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        }

        public bool HasCopyParameter(IMistType operand, IMistType target)
        {
            return EnumClosings.CopyParameter(operand, target) is not null;
        }

        public bool IsEnum(IMistType target)
        {
            return EnumClosings.Declared(target) is not null;
        }

        public bool IsPacked(IMistType target)
        {
            return PackedStorage.IsPacked(target);
        }

        public bool IsIntegralUnwrapped(IMistType operand)
        {
            return IntegralConstant.IsIntegral(PackedStorage.Unwrap(operand));
        }

        public ExplicitCastConversion BuiltInCast(IMistType operand, IMistType target)
        {
            return ConversionClassifier.ClassifyBuiltInCast(operand, target, context.ProgramModel.TypeInterner) switch
            {
                ConversionKind.Identity => ExplicitCastConversion.Identity,
                ConversionKind.Implicit => ExplicitCastConversion.Implicit,
                ConversionKind.Explicit => ExplicitCastConversion.Explicit,
                ConversionKind.None => ExplicitCastConversion.None,
                _ => ExplicitCastConversion.Unclassified,
            };
        }

        public IMistType Lift(IMistType target)
        {
            return OptionalLifting.Lift(target, context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);
        }

        public IFailureValue Publish(CastExpressionUnaryNode node, IFailureValue operand, IMistType target,
            IReadOnlyList<ICastCandidate> called, IMistType result)
        {
            return new CastExpression(node, (Expression)operand, target, called.Count == 0 ? [] : (IReadOnlyList<ConversionFunction>)called, result)
            {
                Captures = values.Captures,
            };
        }
    }
}
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class OperatorBinder
{
    private static Expression BindCast(CastExpressionUnaryNode cast, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var literalTarget = cast.Operand is PostfixExpressionUnaryNode { Primary: var written } && FlagsBinder.IsLiteral(written)
            ? context.Resolver.Resolve(cast.TargetType, ctx.Scope, values)
            : null;
        var flags = literalTarget is null ? null : FlagsTarget.Enum(literalTarget, context.ProgramModel.TypeInterner);

        // Tuple elements can receive targets once the cast destination or an operator provides the slots.
        Expression operand;
        using(ctx.PushTargetType(flags))
        {
            operand = ArgumentBinder.TupleOperand(cast.Operand) is { } literal
                ? ArgumentBinder.BindUnsettledTuple(literal, ctx, context)
                : BindUnary(cast.Operand, ctx, context);
        }

        var target = literalTarget ?? context.Resolver.Resolve(cast.TargetType, ctx.Scope, values);
        if(LiteralBinder.AsRegexLiteral(operand, target) is { } pattern)
        {
            return pattern;
        }

        var interner = context.ProgramModel.TypeInterner;
        var tuple = operand as TupleLiteralExpression;
        var deferred = tuple is not null && TupleArgumentConversion.IsDeferred(tuple);
        var trials = deferred ? ArgumentBinder.TupleTrials(ctx, context) : new(null, null, context.Resolver.ConstructTask);
        var site = (ctx.Scope, context);
        if(tuple is not null && TupleArgumentConversion.Target(tuple, target, interner, trials) is not null)
        {
            var settled = deferred ? LiteralBinder.SettleTuple(tuple, target, ctx, context) : tuple;
            operand = ImplicitConversions.AtTupleElements(settled, target, interner, site);
            return new CastExpression(cast, operand, target, [], target) { Captures = values.Captures };
        }

        var called = CastOperatorSelection.Best(operand, target, interner, trials);
        var selected = called.Count == 1 ? called[0] : null;
        if(deferred && tuple is not null)
        {
            operand = selected is not null ? LiteralBinder.SettleTupleValue(tuple, selected.Parameter, ctx, context)
                : LiteralBinder.SettleTuple(tuple, null, ctx, context);
        }

        if(selected is not null)
        {
            selected.Operator.IsCalled = true;
            context.ProgramModel.ConstructorConstraintClosures.RecordCallable(selected.Operator, selected.Closing, cast, ctx.Scope);
            operand = ImplicitConversions.At(operand, selected.Parameter, interner, site);
        }

        return new CastExpression(cast, operand, target, called, selected?.Result ?? CastResultType(operand.Type, target, context))
        {
            Captures = values.Captures,
        };
    }

    private static IMistType CastResultType(IMistType operand, IMistType target, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;

        if(EnumClosings.CopyParameter(operand, target) is not null)
        {
            return target;
        }

        return (EnumClosings.Declared(target) is not null || (Model.Types.PackedStorage.IsPacked(target) && IntegralConstant.IsIntegral(Model.Types.PackedStorage.Unwrap(operand))))
            && ConversionClassifier.ClassifyBuiltInCast(operand, target, interner) is ConversionKind.Explicit or ConversionKind.None
            ? OptionalLifting.Lift(target, context.Resolver.LookupWellKnown(WellKnownTypes.Void), interner)
            : target
            ;
    }
}
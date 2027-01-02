using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class CallSettlementSite(
    IReadOnlyList<Expression> arguments, CallForm form, TypeSubstitution substitution,
    BindingContext ctx, BuilderContext context) : ICallSettlement
{
    private readonly List<Expression> bound = new(arguments.Count);
    private IReadOnlyList<Expression> placed = [];
    private TypeInterner Interner => context.ProgramModel.TypeInterner;
    public IReadOnlyList<Expression> Settled { get; private set; } = [];
    public int Count => arguments.Count;
    public int Slots => form.Arguments.Count;

    public IFailureValue Argument(int index)
    {
        return arguments[index];
    }

    public CallArgumentKind Kind(IFailureValue value)
    {
        return value switch
        {
            ArrayLiteralExpression => CallArgumentKind.Array,
            MethodGroupExpression => CallArgumentKind.Group,
            TupleLiteralExpression => CallArgumentKind.Tuple,
            SwitchExpression => CallArgumentKind.Switch,
            UnboundLambdaExpression => CallArgumentKind.Lambda,
            UnboundContextualExpression => CallArgumentKind.Contextual,
            _ => CallArgumentKind.Value,
        };
    }

    public bool Deferred(IFailureValue value)
    {
        return TupleArgumentConversion.IsDeferred((Expression)value);
    }

    public bool IsRef(int index)
    {
        return form.Arguments[index].Parameter.Modifier.IsRef;
    }

    public bool Failed(int index)
    {
        return form.Arguments[index].Parameter.IsFailed;
    }

    public IMistType Target(int index)
    {
        return form.Arguments[index].Target;
    }

    public IMistType Declared(int index)
    {
        return form.Arguments[index].Declared.Type;
    }

    public IFunctionType? Shape(IMistType target)
    {
        return ContextualLambdaTarget.Of(target, Interner);
    }

    public bool IsError(IMistType entity)
    {
        return entity is ErrorType;
    }

    public bool IsTypeParameter(IMistType entity)
    {
        return entity is TypeParameter;
    }

    public bool PriorFailure()
    {
        return arguments.Any(Binding.PriorFailure.Of);
    }

    public bool IsAsync(IFailureValue value)
    {
        return value is LambdaExpression { IsAsync: true };
    }

    public IFailureValue Array(IFailureValue value, IMistType? target)
    {
        return ArrayArguments.Settle((ArrayLiteralExpression)value, target, ctx, context);
    }

    public IFailureValue Error(IFailureValue value)
    {
        return new ErrorExpression(((Expression)value).Node);
    }

    public IFailureValue Tuple(IFailureValue value, IMistType target, bool failed)
    {
        return LiteralBinder.SettleTupleValue((TupleLiteralExpression)value, target, ctx, context, failed);
    }

    public IFailureValue Enter(IFailureValue value, IMistType target)
    {
        return TupleLiteralSlots.Entering((Expression)value, target, Interner, substitution);
    }

    public IFailureValue Contextual(IFailureValue value, IMistType target, bool failed)
    {
        return ContextualExpressionTrials.BindAgainst((UnboundContextualExpression)value, target, ctx, context, failed);
    }

    public IFailureValue Lambda(IFailureValue value, IMistType target, bool failed)
    {
        return LambdaTrials.BindAgainst((UnboundLambdaExpression)value, target, ctx, context, failed);
    }

    public IFailureValue Parameters(IFailureValue value, IReadOnlyList<IMistType> parameters)
    {
        return LambdaBinder.BindWithParameters(((UnboundLambdaExpression)value).Lambda, parameters, ctx, context);
    }

    public void InferResult(IFailureValue value)
    {
        ((LambdaExpression)value).ResultInferred = true;
    }

    public void Keep(IFailureValue value)
    {
        bound.Add((Expression)value);
    }

    public void Lend()
    {
        placed = SpreadPlaces.Lent(bound, form);
    }

    public void Groups()
    {
        Settled = MethodGroupConversion.Settle(placed, form, context, ctx.Scope);
    }
}
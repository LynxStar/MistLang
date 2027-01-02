using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

public enum ExplicitCastConversion
{
    Identity,
    Implicit,
    Explicit,
    None,
    Unclassified,
}

internal interface IExplicitCastSteps
{
    bool IsFlagsLiteral(PostfixNode written);
    IMistType Resolve(TypeReferenceNode written);
    IMistType? FlagsTarget(IMistType target);
    TupleLiteralExpressionPrimaryNode? TupleOperand(UnaryNode written);
    IFailureValue BindTuple(TupleLiteralExpressionPrimaryNode written, IMistType? target);
    IFailureValue BindUnary(UnaryNode written, IMistType? target);
    IFailureValue? Regex(IFailureValue operand, IMistType target);
    bool IsTuple(IFailureValue operand);
    bool IsDeferred(IFailureValue operand);
    void DeferredTrials();
    void TaskTrials();
    bool TupleTarget(IFailureValue operand, IMistType target);
    IFailureValue SettleTuple(IFailureValue operand, IMistType? target);
    IFailureValue SettleTupleValue(IFailureValue operand, IMistType target);
    IFailureValue ConvertTuple(IFailureValue operand, IMistType target);
    IReadOnlyList<ICastCandidate> Best(IFailureValue operand, IMistType target);
    void MarkCalled(ICastCandidate selected);
    void RecordClosing(ICastCandidate selected, CastExpressionUnaryNode node);
    IFailureValue Convert(IFailureValue operand, IMistType target);
    bool HasCopyParameter(IMistType operand, IMistType target);
    bool IsEnum(IMistType target);
    bool IsPacked(IMistType target);
    bool IsIntegralUnwrapped(IMistType operand);
    ExplicitCastConversion BuiltInCast(IMistType operand, IMistType target);
    IMistType Lift(IMistType target);
    IFailureValue Publish(CastExpressionUnaryNode node, IFailureValue operand, IMistType target,
        IReadOnlyList<ICastCandidate> called, IMistType result);
}

internal static class ExplicitCastBinding
{
    public static IFailureValue Bind(CastExpressionUnaryNode cast, IExplicitCastSteps steps)
    {
        IMistType? literalTarget = null;
        if(cast.Operand is PostfixExpressionUnaryNode postfix && steps.IsFlagsLiteral(postfix.Primary))
        {
            literalTarget = steps.Resolve(cast.TargetType);
        }

        var flags = literalTarget is null ? null : steps.FlagsTarget(literalTarget);
        var operand = steps.TupleOperand(cast.Operand) is { } literal ? steps.BindTuple(literal, flags) : steps.BindUnary(cast.Operand, flags);
        var target = literalTarget ?? steps.Resolve(cast.TargetType);
        if(steps.Regex(operand, target) is { } pattern)
        {
            return pattern;
        }

        var tuple = steps.IsTuple(operand);
        var deferred = tuple && steps.IsDeferred(operand);
        if(deferred)
        {
            steps.DeferredTrials();
        }
        else
        {
            steps.TaskTrials();
        }

        if(tuple && steps.TupleTarget(operand, target))
        {
            var settled = deferred ? steps.SettleTuple(operand, target) : operand;
            operand = steps.ConvertTuple(settled, target);
            return steps.Publish(cast, operand, target, [], target);
        }

        var called = steps.Best(operand, target);
        var selected = called.Count == 1 ? called[0] : null;
        if(deferred)
        {
            operand = selected is not null ? steps.SettleTupleValue(operand, selected.Parameter)
                : steps.SettleTuple(operand, null);
        }

        if(selected is not null)
        {
            steps.MarkCalled(selected);
            steps.RecordClosing(selected, cast);
            operand = steps.Convert(operand, selected.Parameter);
        }

        return steps.Publish(cast, operand, target, called, selected?.Result ?? ResultType(operand.Type, target, steps));
    }

    public static IMistType ResultType(IMistType operand, IMistType target, IExplicitCastSteps steps)
    {
        if(steps.HasCopyParameter(operand, target))
        {
            return target;
        }

        if(steps.IsEnum(target) || (steps.IsPacked(target) && steps.IsIntegralUnwrapped(operand)))
        {
            var conversion = steps.BuiltInCast(operand, target);
            if(conversion is ExplicitCastConversion.Explicit or ExplicitCastConversion.None)
            {
                return steps.Lift(target);
            }
        }

        return target;
    }
}
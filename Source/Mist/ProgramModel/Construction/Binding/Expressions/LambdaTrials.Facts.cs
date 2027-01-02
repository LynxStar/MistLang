using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed partial class LambdaTrials : ILambdaTrialFacts
{
    private TypeInterner Interner => context.ProgramModel.TypeInterner;

    IMistType ILambdaTrialFacts.Error => ErrorType.Instance;

    IMistType ILambdaTrialFacts.Unbound => UnboundLambdaType.Instance;

    bool ILambdaTrialFacts.RetainTask => retainTaskResult;

    bool ILambdaTrialFacts.IsLambda(IFailureValue value)
    {
        return value is LambdaExpression;
    }

    bool ILambdaTrialFacts.IsAsync(IFailureValue lambda)
    {
        return ((LambdaExpression)lambda).IsAsync;
    }

    bool ILambdaTrialFacts.Foreign(IFailureValue lambda)
    {
        return FlagsBinder.HoldsForeignElement((LambdaExpression)lambda, ctx.Flags.IsSecondChoice, Interner);
    }

    IFailureValue? ILambdaTrialFacts.Result(IFailureValue lambda)
    {
        return ((LambdaExpression)lambda).Result;
    }

    bool ILambdaTrialFacts.IsImplicitInvocation(IFailureValue value)
    {
        return value is InvocationExpression { IsImplicit: true };
    }

    IMistType? ILambdaTrialFacts.Dropped(IFailureValue value)
    {
        return TaskResult.Dropped((Expression)value)?.Type;
    }

    IFunctionType? ILambdaTrialFacts.Target(IMistType target)
    {
        return ContextualLambdaTarget.Of(target, Interner);
    }

    int ILambdaTrialFacts.ParameterCount(IFailureValue lambda)
    {
        return ((LambdaExpression)lambda).Parameters.Count;
    }

    IMistType ILambdaTrialFacts.Parameter(IFailureValue lambda, int index)
    {
        return ((LambdaExpression)lambda).Parameters[index].Type;
    }

    bool ILambdaTrialFacts.Identity(IMistType left, IMistType right)
    {
        return ConversionRelation.IsIdentity(left, right);
    }

    bool ILambdaTrialFacts.Admits(IMistType source, IMistType target)
    {
        return ConversionRelation.IsImplicit(source, target);
    }

    IFailureValue ILambdaTrialFacts.Bind(IFailureValue lambda, IReadOnlyList<IMistType> inputs)
    {
        return BindWithParameters((UnboundLambdaExpression)lambda, inputs);
    }

    IMistType ILambdaTrialFacts.Signature(IReadOnlyList<IMistType> inputs, IMistType result, bool pure)
    {
        return Interner.GetOrCreateFunctionType(inputs, result, pure);
    }

    IMistType ILambdaTrialFacts.Yielded(IMistType result, bool asynchronous)
    {
        return TaskResult.Yielded(result, asynchronous);
    }

    bool ILambdaTrialFacts.IsVoid(IMistType target)
    {
        return OptionalUnion.IsVoid(target);
    }

    bool ILambdaTrialFacts.AllReturns(IFailureValue lambda, Func<IFailureValue, bool> visit)
    {
        var bound = (LambdaExpression)lambda;
        if(bound.Result is { } result)
        {
            return visit(result);
        }

        foreach(var returned in LambdaBinder.Returns(bound.Body!))
        {
            if(returned.Value is { } value && !visit(value))
            {
                return false;
            }
        }

        return true;
    }

    int ILambdaTrialFacts.ArmCount(IFailureValue value)
    {
        return value is SwitchExpression selection ? selection.Arms.Count : -1;
    }

    IFailureValue ILambdaTrialFacts.Arm(IFailureValue value, int index)
    {
        return ((SwitchExpression)value).Arms[index].Result;
    }

    bool ILambdaTrialFacts.Converted(IFailureValue value)
    {
        return value is ImplicitConversionExpression;
    }

    bool ILambdaTrialFacts.Implicit(IMistType source, IMistType target)
    {
        return ConversionClassifier.IsImplicit(source, target, Interner);
    }

    bool ILambdaTrialFacts.Constant(IFailureValue value, IMistType target)
    {
        return ConstantConversion.Fits((Expression)value, target);
    }

    bool ILambdaTrialFacts.TupleFits(IFailureValue value, IMistType target)
    {
        return TupleLiteralConversion.Fits((Expression)value, target, Interner);
    }

    bool ILambdaTrialFacts.TupleLiteral(IFailureValue value)
    {
        return value is TupleLiteralExpression;
    }

    bool ILambdaTrialFacts.TupleType(IMistType target)
    {
        return ConversionClassifier.Normalized(target, Interner) is ITupleType;
    }

    IMistType? ILambdaTrialFacts.TupleTarget(IFailureValue value, IMistType target)
    {
        return TupleLiteralConversion.Target((TupleLiteralExpression)value, target, Interner);
    }

    int ILambdaTrialFacts.CompareTuple(IFailureValue value, IMistType left, IMistType right)
    {
        return TupleLiteralConversion.Compare((TupleLiteralExpression)value, left, right, Interner);
    }

    int ILambdaTrialFacts.CompareConversions(IMistType source, IMistType left, IMistType right)
    {
        return OverloadResolution.CompareConversions(source, left, right);
    }
}
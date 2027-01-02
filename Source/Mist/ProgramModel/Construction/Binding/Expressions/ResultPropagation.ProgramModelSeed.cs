using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IResultPropagationSteps
{
    IFailureValue Keep();
    IFailureValue ReadError(IMistType error);
    IFailureValue Convert(IFailureValue value, IMistType? target);
    IFailureValue Construct(IFailureValue payload, IConstructedType result, ResultCase selected);
    IFailureValue Propagate(ResultShape result, IFailureValue error, IFailureValue returned);
}

internal static class ResultPropagation
{
    public static IFailureValue Bind(IFailureValue operand, IMistType? returnType, IResultPropagationSteps steps, ITypeReading reading)
    {
        if(ResultRecognition.ShapeOf(operand.Type, reading) is ResultShape result)
        {
            var error = steps.ReadError(result.Error);
            if(ResultRecognition.ShapeOf(returnType, reading) is ResultShape target)
            {
                var payload = steps.Convert(error, target.Error);
                return steps.Propagate(result, error, steps.Construct(payload, target.Type, ResultCase.Failure));
            }

            return steps.Propagate(result, error, steps.Convert(error, returnType));
        }

        return steps.Keep();
    }

    public static IMistType? ProjectionTarget(PostfixNode node, IMistType? target, ITypeReading reading)
    {
        if(node.Suffix.Length != 1
            || (node.Target is not TypeLiteralExpressionPrimaryNode && node.Target is not ParenthesizedExpressionPrimaryNode))
        {
            return null;
        }

        var suffix = node.Suffix[0];
        if(suffix is PropagationSuffixPostfixSuffixNode)
        {
            return target;
        }

        if(suffix is MethodCallSuffixPostfixSuffixNode call && call.Arguments is null && call.TypeArgs is null
            && ResultRecognition.ShapeOf(target, reading) is ResultShape result)
        {
            if(call.Name.Lexeme == "AsSuccess")
            {
                return result.Success;
            }

            if(call.Name.Lexeme == "AsFailure")
            {
                return result.Error;
            }
        }

        return null;
    }
}
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ResultPropagationBinder
{
    public static Expression Bind(SyntaxNode node, Expression operand, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ResultPropagation.Bind(operand, ctx.ReturnType, new Steps(node, operand, ctx, context), TypeReading.Instance);
    }

    public static IMistType? ProjectionTarget(PostfixNode node, BindingContext ctx)
    {
        return ResultPropagation.ProjectionTarget(node, ctx.TargetType, TypeReading.Instance);
    }

    private sealed class Steps(SyntaxNode node, Expression operand, BindingContext ctx, BuilderContext context) : IResultPropagationSteps
    {
        public IFailureValue Keep()
        {
            return new ResultIdentityExpression(node, operand);
        }

        public IFailureValue ReadError(IMistType error)
        {
            return new ElementReadExpression(node, error, operand);
        }

        public IFailureValue Convert(IFailureValue value, IMistType? target)
        {
            return ImplicitConversions.At((Expression)value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        }

        public IFailureValue Construct(IFailureValue payload, IConstructedType result, ResultCase selected)
        {
            return new ResultConstructionExpression(node, (Expression)payload, (ConstructedType)result, selected);
        }

        public IFailureValue Propagate(ResultShape result, IFailureValue error, IFailureValue returned)
        {
            return new ResultPropagationExpression(node, operand, new ResultTypes((ConstructedType)result.Type, result.Success, result.Error),
                (ElementReadExpression)error, new ReturnStatement((Expression)returned, ctx.ReturnType));
        }
    }
}
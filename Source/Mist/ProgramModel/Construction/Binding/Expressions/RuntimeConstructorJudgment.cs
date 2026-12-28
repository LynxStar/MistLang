using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class RuntimeConstructorJudgment
{
    public static (IReadOnlyList<Expression> Arguments, OverloadChoice<Constructor> Choice)? Select(
        IMistType type,
        ConcreteType definition,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool> argumentIsRef,
        ArgumentListNode? written,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        if(arguments.Count == 0 || type is Newtype or ConstructedType { Definition: Newtype }
            || definition.RuntimeConstructors?.Value is not { Count: > 0 } runtime)
        {
            return null;
        }

        var interner = context.ProgramModel.TypeInterner;
        var (tried, choice) = FlagsBinder.Choose(arguments, written, ctx, context, values => OverloadResolution.Select(
            runtime, values, type as ConstructedType, null, interner, argumentIsRef,
            lambdas: new LambdaTrials(ctx, context), contextual: new ContextualExpressionTrials(ctx, context),
            constructTask: context.Resolver.ConstructTask, judgesLone: true,
            fallbackConversion: (value, target) => interner.Describe(value).StandardTo(target, shape => accepts(value, shape)).IsProven));

        if(choice.Selected is null)
        {
            choice.FailureExpression = OverloadFailure.Retain(
                choice, runtime, tried, $"constructor '{MistType.StripArity(definition.Name)}'", node, context.Diagnostics);
        }

        return (tried, choice);

        bool accepts(Expression argument, IFunctionType target)
        {
            return argument is MethodGroupExpression group
                ? MethodGroupConversion.Accepts(group, target, interner, context.Resolver.ConstructTask)
                : argument is LambdaExpression { Node: LambdaExpressionNode written }
                    && new LambdaTrials(ctx, context).Fits(new UnboundLambdaExpression(written), target);
        }
    }
}
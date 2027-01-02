using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class TypeParameterConstruction
{
    public static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) Bind(
        TypeParameter parameter,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        return FlagsConstruction.Bind(parameter, argumentList, node, ctx, context, asWritten) ?? asWritten(ctx, context);

        (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) asWritten(BindingContext binding, BuilderContext builder)
        {
            return BindAsWritten(parameter, argumentList, node, binding, builder);
        }
    }

    private static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) BindAsWritten(
        TypeParameter parameter,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        var bound = ArgumentBinder.Bind(argumentList, new List<Constructor>(), ctx, context);
        var result = ConstructionTrials.Decide(
            parameter.HasInvalidConstraints, ConstructorConstraintSelection.Overloads(parameter), new ConstructionCall(bound, ctx, context));
        var choice = (result.Choice as ConstructionCall.Chosen)?.Choice ?? new OverloadChoice<Constructor> { Selected = null };
        var arguments = result.Arguments as IReadOnlyList<Expression> ?? [.. result.Arguments.Cast<Expression>()];

        switch(result.Outcome)
        {
            case ConstructionOutcome.Settled:
                return (bound with { Arguments = ArgumentBinder.Settle(arguments, choice.Form, choice.Substitution, ctx, context) }, choice);
            case ConstructionOutcome.Ambiguous:
                choice.FailureExpression = OverloadFailure.Retain(
                    choice, choice.Ambiguous, arguments, $"constructor '{parameter.Name}'", node, context.Diagnostics);
                break;
            case ConstructionOutcome.Refused:
                choice.FailureExpression = ConstructorConstraintSelection.Refuse(parameter, arguments, node, context.Diagnostics);
                break;
        }

        return (bound, choice);
    }
}
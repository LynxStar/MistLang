using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The second choice of <c>new T(...)</c>, made among the constraints as an ordinary construction chooses among
/// constructors. It is made only where the arguments as written reach no constraint and only for a literal that could
/// be a flags value, and both are settled by trial: binding the arguments twice for real would declare their
/// variables twice.
/// </summary>
internal static class FlagsConstruction
{
    public static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice)? Bind(
        TypeParameter parameter,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context,
        Func<(ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice)> asWritten)
    {
        if(argumentList is null || parameter.HasInvalidConstraints || !HoldsLiteral(argumentList))
        {
            return null;
        }

        var (first, failed) = ctx.Flags.Withhold(() => FlagsBinder.Trial(asWritten, ctx, context)).Result;

        if(!failed && first.Choice.FailureExpression is null)
        {
            return null;
        }

        var overloads = ConstructorConstraintSelection.Overloads(parameter);
        var second = FlagsBinder.Trial(choose, ctx, context).Bound;

        return (second.Choice.FailureExpression is null || second.Choice.Ambiguous.Count > 0)
            && CouldCombine(second.Bound.Arguments, overloads, context)
                ? choose()
                : null;

        (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) choose()
        {
            return Choose(parameter, overloads, argumentList, node, ctx, context);
        }
    }

    public static bool IsCombination(Expression value, IMistType target, TypeInterner interner)
    {
        return value switch
        {
            SwitchExpression selection => selection.Arms.Any(arm => IsCombination(arm.Result, target, interner)),
            ArrayLiteralExpression { Type: ConstructedType array } => FlagsTarget.Of(
                target, element => interner.GetOrCreateConstructedType(array.Definition, [element, .. array.TypeArguments.Skip(1)]), interner) is not null,
            _ => false,
        };
    }

    private static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) Choose(
        TypeParameter parameter,
        List<Constructor> overloads,
        ArgumentListNode argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        var bound = ArgumentBinder.Bind(argumentList, overloads, ctx, context);
        var (arguments, choice) = ArrayArguments.Choose(bound.Arguments, argumentList, ctx, context, (tried, retypesArrays) => OverloadResolution.Select(
            overloads, tried, receiver: null, typeArguments: null, context.ProgramModel.TypeInterner,
            bound.WrittenRef, lambdas: new LambdaTrials(ctx, context), contextual: new ContextualExpressionTrials(ctx, context),
            constructTask: context.Resolver.ConstructTask, retypesArrays: retypesArrays, readsEnums: !ctx.Enums.IsWithheld));

        if(choice.Selected is null)
        {
            choice.FailureExpression = OverloadFailure.Retain(
                choice, choice.Ambiguous.Count > 0 ? choice.Ambiguous : overloads, arguments, $"constructor '{parameter.Name}'", node, context.Diagnostics);
            return (bound with { Arguments = arguments }, choice);
        }

        return (bound with { Arguments = ArgumentBinder.Settle(arguments, choice.Selected.ParametersList, choice.Substitution, ctx, context) }, choice);
    }

    private static bool CouldCombine(IReadOnlyList<Expression> arguments, List<Constructor> overloads, BuilderContext context)
    {
        return arguments.Any(argument => HoldsCombination(argument, context.ProgramModel.TypeInterner))
            || overloads.Exists(overload => overload.ParametersList.Count == arguments.Count
                && arguments.Zip(overload.ParametersList).Any(pair => IsLiteral(pair.First) && FlagsBinder.Target(pair.Second.Type, context) is not null));
    }

    private static bool HoldsCombination(Expression value, TypeInterner interner)
    {
        return value is FlagsLiteralExpression
            || TypeParameterConstruction.Parts(value, value.Type, interner).Any(part => HoldsCombination(part.Value, interner));
    }

    private static bool IsLiteral(Expression argument)
    {
        return argument is UnboundContextualExpression { Syntax: var written }
            ? FlagsBinder.IsLiteral(written)
            : argument.Node is ArrayLiteralExpressionPrimaryNode;
    }

    private static bool HoldsLiteral(Storm.Runtime.SyntaxNode? node)
    {
        return node is ArrayLiteralExpressionPrimaryNode || node?.Children().Any(HoldsLiteral) == true;
    }
}
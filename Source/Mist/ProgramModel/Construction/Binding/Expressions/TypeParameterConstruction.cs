using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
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
        var arguments = bound.Arguments;
        var interner = context.ProgramModel.TypeInterner;
        var candidates = ConstructorConstraintSelection.Overloads(parameter)
            .FindAll(candidate => candidate.ParametersList.Count == arguments.Count);
        var choice = new OverloadChoice<Constructor> { Selected = null };

        if(parameter.HasInvalidConstraints)
        {
            return (bound, choice);
        }

        var fitting = candidates.FindAll(candidate => candidate.ParametersList.Index().All(pair =>
            ConstructorConstraintSelection.Fits(arguments[pair.Index], pair.Item.Type, context)));
        if(fitting.Count > 0)
        {
            if(bound.WrittenRef.Contains(true) || arguments.Any(argument => argument is SpreadExpression || PriorFailure.Of(argument)))
            {
                return (bound, choice);
            }

            choice = ctx.Enums.Choose(arguments, context, () => OverloadResolution.Select(
                fitting, arguments, receiver: null, typeArguments: null, interner,
                constructTask: context.Resolver.ConstructTask, readsEnums: !ctx.Enums.IsWithheld), selected => selected);
            if(ArrayArguments.IsUnanswered(choice))
            {
                choice = OverloadResolution.RankConstructors(fitting, arguments, receiver: null, interner);
            }
        }
        else if(!arguments.Any(PriorFailure.Of)
            && FlagsBinder.Retry(ctx, () => Retargeted(candidates, bound, ctx, context)) is { } targeted)
        {
            choice = targeted.Choice;
            arguments = targeted.Arguments;
        }

        if(choice.Selected is null)
        {
            choice.FailureExpression = choice.Ambiguous.Count > 0
                ? OverloadFailure.Retain(choice, choice.Ambiguous, arguments, $"constructor '{parameter.Name}'", node, context.Diagnostics)
                : ConstructorConstraintSelection.Refuse(parameter, arguments, node, context.Diagnostics);
            return (bound, choice);
        }

        return (bound with { Arguments = ArgumentBinder.Settle(arguments, choice.Form, choice.Substitution, ctx, context) }, choice);
    }

    private sealed record TargetedCall(IReadOnlyList<Expression> Arguments, OverloadChoice<Constructor> Choice);

    private static TargetedCall? Retargeted(
        List<Constructor> candidates, ArgumentBinder.BoundArguments bound, BindingContext ctx, BuilderContext context)
    {
        var (arguments, writtenRef, _) = bound;
        var interner = context.ProgramModel.TypeInterner;
        var checks = arguments.Select(_ => new Dictionary<IMistType, ArgumentCheck>(ReferenceEqualityComparer.Instance)).ToArray();
        var fitting = candidates.FindAll(candidate => candidate.ParametersList.Index().All(pair =>
            check(pair.Index, pair.Item.Type).Evidence.IsProven));
        if(fitting.Count == 0)
        {
            return null;
        }

        var choice = OverloadResolution.RankConstructors(fitting, arguments, receiver: null, interner);
        return choice.Selected is { } winner
            ? new TargetedCall([.. winner.ParametersList.Select((parameter, i) =>
                check(i, parameter.Type).Attempt?.Apply(report: false) ?? arguments[i])], choice)
            : new TargetedCall(arguments, choice);

        ArgumentCheck check(int i, IMistType target)
        {
            if(!checks[i].TryGetValue(target, out var result))
            {
                var fits = ConstructorConstraintSelection.Fits(arguments[i], target, context);
                var fixedArgument = writtenRef[i] || arguments[i] is MethodGroupExpression;
                var attempt = fits || fixedArgument ? null : Trial(bound.Written[i], target, ctx, context);
                var evidence = fits ? ConversionEvidence.Proven(ConversionReason.Assignable)
                    : attempt is null ? ConversionEvidence.Impossible(ConversionReason.FixedArgument)
                    : attempt.Failed || PriorFailure.Of(attempt.Bound) ? ConversionEvidence.Impossible(ConversionReason.BindingFailure)
                    : interner.Describe(attempt.Bound).To(target);
                result = new ArgumentCheck(evidence, attempt);
                checks[i].Add(target, result);
            }

            return result;
        }
    }

    private static BindingAttempt<Expression> Trial(
        ExpressionNode expression, IMistType target, BindingContext ctx, BuilderContext context)
    {
        return ctx.Attempt(context, (child, builder) => ImplicitConversions.At(
            ContextualExpressionTrials.BindAgainst(new UnboundContextualExpression(expression), target, child, builder),
            target, builder.ProgramModel.TypeInterner, (child.Scope, builder)), nestedScope: true);
    }

    private readonly record struct ArgumentCheck(ConversionEvidence Evidence, BindingAttempt<Expression>? Attempt);
}
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Answers selection's questions about one call's unbound lambdas by binding each against what a
/// candidate would give it, withholding the diagnostics and discarding the registries, so a binding made
/// under a candidate that loses leaves no trace. Each answer is kept per lambda and types, since every
/// candidate asks what the lambda returns and, from two candidates up, whether it fits.
/// <para>
/// A trial sees what BINDING reports and what the body's result type says, not what Stage 5 will refuse
/// in the finished model: an operator no type admits types as an error without a word from the binder,
/// which is why an error-typed result does not fit, but a refusal buried deeper in the body is invisible
/// here and the candidate stays applicable.
/// </para>
/// </summary>
internal sealed partial class LambdaTrials(BindingContext ctx, BuilderContext context, bool retainTaskResult = false) : ILambdaTrials
{
    private readonly Dictionary<UnboundLambdaExpression, IReadOnlyList<IMistType?>> stated = [];

    private readonly Dictionary<(UnboundLambdaExpression, IMistType), LambdaReadings.Reading> byTarget = [];

    private readonly List<(UnboundLambdaExpression Lambda, IReadOnlyList<IMistType> Parameters, LambdaReadings.Reading Outcome)> byParameters = [];

    public IReadOnlyList<IMistType?> StatedParameterTypes(UnboundLambdaExpression lambda)
    {
        if(!stated.TryGetValue(lambda, out var types))
        {
            types = ctx.Attempt(context, (child, builder) => LambdaBinder.StatedParameterTypes(lambda.Lambda, child, builder)).Bound;
            stated[lambda] = types;
        }

        return types;
    }

    public IMistType? ResultType(UnboundLambdaExpression lambda, IReadOnlyList<IMistType> parameterTypes)
    {
        return LambdaSelection.Inferred(BindWithParameters(lambda, parameterTypes), this);
    }

    private Expression BindWithParameters(UnboundLambdaExpression lambda, IReadOnlyList<IMistType> parameterTypes)
    {
        var existing = byParameters.Find(entry => ReferenceEquals(entry.Lambda, lambda)
            && entry.Parameters.Count == parameterTypes.Count
            && entry.Parameters.Zip(parameterTypes).All(pair => ReferenceEquals(pair.First, pair.Second)));

        var trial = existing.Outcome;

        if(trial is null)
        {
            trial = Try(lambda.Lambda, parameterTypes, isTarget: false, (child, builder) => LambdaBinder.BindWithParameters(lambda.Lambda, parameterTypes, child, builder), ctx, context);
            byParameters.Add((lambda, parameterTypes, trial));
        }

        return trial.Bound;
    }

    public bool Fits(UnboundLambdaExpression lambda, IMistType parameterType)
    {
        if(!byTarget.TryGetValue((lambda, parameterType), out var trial))
        {
            trial = TryAgainst(lambda, parameterType, ctx, context);
            byTarget[(lambda, parameterType)] = trial;
        }

        return LambdaSelection.Fits(trial.Bound, trial.Failed, parameterType, this);
    }

    public int Compare(UnboundLambdaExpression lambda, IMistType left, IMistType right)
    {
        return LambdaSelection.Compare(lambda, left, right, this);
    }

    internal (IMistType Source, int? TupleOrder) ComparisonSource(UnboundLambdaExpression lambda, IMistType left, IMistType right)
    {
        var comparison = LambdaSelection.ComparisonSource(lambda, left, right, this);
        return (comparison.Source, comparison.TupleOrder);
    }

    internal static Expression BindAgainst(
        UnboundLambdaExpression lambda, IMistType? target, BindingContext ctx, BuilderContext context, bool targetIsFailed = false)
    {
        using(ctx.PushTargetType(target, targetIsFailed))
        {
            return LambdaBinder.Bind(lambda.Lambda, ctx, context);
        }
    }

    internal static IMistType? NaturalType(LambdaExpressionNode node, BindingContext ctx, BuilderContext context)
    {
        if(LambdaBinder.NeedsParameterTypes(node))
        {
            return null;
        }

        var (bound, failed) = TryAgainst(new UnboundLambdaExpression(node), null, ctx, context);

        return LambdaSelection.Natural(failed, (bound as LambdaExpression)?.Type, ErrorType.Instance);
    }

    internal static LambdaReadings.Reading TryAgainst(
        UnboundLambdaExpression lambda, IMistType? target, BindingContext ctx, BuilderContext context)
    {
        return Try(lambda.Lambda, [target], isTarget: true, (child, builder) => BindAgainst(lambda, target, child, builder), ctx, context);
    }

    private static LambdaReadings.Reading Try(
        LambdaExpressionNode lambda, IReadOnlyList<IMistType?> given, bool isTarget, Func<BindingContext, BuilderContext, Expression> bind, BindingContext ctx, BuilderContext context)
    {
        return ctx.LambdaReadings.Try(lambda, given, isTarget, ctx, context, (child, builder) =>
        {
            using(child.PushTargetType(null))
            {
                return bind(child, builder);
            }
        });
    }
}
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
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
internal sealed class LambdaTrials(BindingContext ctx, BuilderContext context, bool retainTaskResult = false) : ILambdaTrials
{
    private readonly Dictionary<UnboundLambdaExpression, IReadOnlyList<IMistType?>> stated = [];

    private readonly Dictionary<(UnboundLambdaExpression, IMistType), LambdaReadings.Reading> byTarget = [];

    private readonly List<(UnboundLambdaExpression Lambda, IReadOnlyList<IMistType> Parameters, LambdaReadings.Reading Outcome)> byParameters = [];

    public IReadOnlyList<IMistType?> StatedParameterTypes(UnboundLambdaExpression lambda)
    {
        if(!stated.TryGetValue(lambda, out var types))
        {
            types = Run(() => LambdaBinder.StatedParameterTypes(lambda.Lambda, ctx, context), context).Bound;
            stated[lambda] = types;
        }

        return types;
    }

    public IMistType? ResultType(UnboundLambdaExpression lambda, IReadOnlyList<IMistType> parameterTypes)
    {
        return BindWithParameters(lambda, parameterTypes) is LambdaExpression { Type: IFunctionType function } bound
            ? InferredResult(bound, function)
            : ErrorType.Instance;
    }

    private Expression BindWithParameters(UnboundLambdaExpression lambda, IReadOnlyList<IMistType> parameterTypes)
    {
        var existing = byParameters.Find(entry => ReferenceEquals(entry.Lambda, lambda)
            && entry.Parameters.Count == parameterTypes.Count
            && entry.Parameters.Zip(parameterTypes).All(pair => ReferenceEquals(pair.First, pair.Second)));

        var trial = existing.Outcome;

        if(trial is null)
        {
            trial = Try(lambda.Lambda, parameterTypes, isTarget: false, () => LambdaBinder.BindWithParameters(lambda.Lambda, parameterTypes, ctx, context), ctx, context);
            byParameters.Add((lambda, parameterTypes, trial));
        }

        return trial.Bound;
    }

    private IMistType InferredResult(LambdaExpression bound, IFunctionType function)
    {
        // A boundary that adapts a task reads the callable's result as the task it hands back, where an
        // ordinary sync context would have awaited that task down to its value. Only the result the
        // callable itself returns is kept whole: an auto-await inside a larger result expression still
        // runs, so `() => Read().Length` reads Length off the awaited text rather than off the task.
        return retainTaskResult && RetainedTask(bound) is { } retained ? retained : function.ReturnType;
    }

    private static IMistType? RetainedTask(LambdaExpression lambda)
    {
        return lambda.Result is InvocationExpression { IsImplicit: true } dropped && TaskResult.Dropped(dropped) is { } task
            ? task.Type
            : null;
    }

    public bool Fits(UnboundLambdaExpression lambda, IMistType parameterType)
    {
        var interner = context.ProgramModel.TypeInterner;

        if(!byTarget.TryGetValue((lambda, parameterType), out var trial))
        {
            trial = TryAgainst(lambda, parameterType, ctx, context);
            byTarget[(lambda, parameterType)] = trial;
        }

        if(trial.Failed || trial.Bound is not LambdaExpression bound || FlagsBinder.HoldsForeignElement(bound, ctx.Flags.IsSecondChoice, interner))
        {
            return false;
        }

        return ContextualLambdaTarget.Of(parameterType, interner) is { } shape
            ? Same(bound.Parameters.Select(parameter => parameter.Type).ToList(), shape.ParameterTypes)
                && Produces(bound, shape.ReturnType, interner)
            : ConversionRelation.IsImplicit(bound.Type, parameterType);
    }

    public int Compare(UnboundLambdaExpression lambda, IMistType left, IMistType right)
    {
        var (source, tupleOrder) = ComparisonSource(lambda, left, right);
        return tupleOrder ?? OverloadResolution.CompareConversions(source, left, right);
    }

    internal (IMistType Source, int? TupleOrder) ComparisonSource(UnboundLambdaExpression lambda, IMistType left, IMistType right)
    {
        var interner = context.ProgramModel.TypeInterner;

        if(ContextualLambdaTarget.Of(left, interner) is { } leftShape
            && ContextualLambdaTarget.Of(right, interner) is { } rightShape
            && Same(leftShape.ParameterTypes, rightShape.ParameterTypes)
            && BindWithParameters(lambda, leftShape.ParameterTypes) is LambdaExpression { Type: IFunctionType function } bound
            && InferredResult(bound, function) is var result and not ErrorType)
        {
            var source = interner.GetOrCreateFunctionType(leftShape.ParameterTypes, result, leftShape.IsPure || rightShape.IsPure);
            return (source, CompareTupleResults(bound, leftShape.ReturnType, rightShape.ReturnType, interner));
        }

        return (UnboundLambdaType.Instance, null);
    }

    private static int? CompareTupleResults(LambdaExpression lambda, IMistType left, IMistType right, TypeInterner interner)
    {
        left = ResultTarget(lambda, left);
        right = ResultTarget(lambda, right);
        var leftIsTuple = ConversionClassifier.Normalized(left, interner) is ITupleType;
        var rightIsTuple = ConversionClassifier.Normalized(right, interner) is ITupleType;
        // Two union results compare as whole types because their other constituents can differ.
        if(!leftIsTuple && !rightIsTuple)
        {
            return null;
        }

        var better = 0;
        foreach(var result in Results(lambda).SelectMany(ResultLeaves))
        {
            if(result is not TupleLiteralExpression tuple)
            {
                return null;
            }

            var leftTarget = leftIsTuple ? left : TupleLiteralConversion.Target(tuple, left, interner) ?? left;
            var rightTarget = rightIsTuple ? right : TupleLiteralConversion.Target(tuple, right, interner) ?? right;
            var comparison = CompareTupleResult(tuple, leftTarget, rightTarget, interner);
            if(comparison != 0)
            {
                if(better != 0 && better != comparison)
                {
                    return 0;
                }

                better = comparison;
            }
        }

        return better == 0 ? null : better;
    }

    private static int CompareTupleResult(TupleLiteralExpression tuple, IMistType left, IMistType right, TypeInterner interner)
    {
        var leftDiscards = OptionalUnion.IsVoid(left);
        var rightDiscards = OptionalUnion.IsVoid(right);
        if(leftDiscards != rightDiscards)
        {
            return leftDiscards ? 1 : -1;
        }

        return TupleLiteralConversion.Compare(tuple, left, right, interner);
    }

    private static bool Same(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count
            && left.Zip(right).All(pair => ReferenceEquals(pair.First, pair.Second) || ConversionRelation.IsIdentity(pair.First, pair.Second));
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

        return !failed && bound is LambdaExpression { Type: IFunctionType { ReturnType: not ErrorType } }
            ? bound.Type
            : null;
    }

    internal static LambdaReadings.Reading TryAgainst(
        UnboundLambdaExpression lambda, IMistType? target, BindingContext ctx, BuilderContext context)
    {
        return Try(lambda.Lambda, [target], isTarget: true, () => BindAgainst(lambda, target, ctx, context), ctx, context);
    }

    private static LambdaReadings.Reading Try(
        LambdaExpressionNode lambda, IReadOnlyList<IMistType?> given, bool isTarget, Func<Expression> bind, BindingContext ctx, BuilderContext context)
    {
        return ctx.LambdaReadings.Try(lambda, given, isTarget, ctx, () =>
        {
            var (bound, failed) = Run(() =>
            {
                using(ctx.PushTargetType(null))
                {
                    return bind();
                }
            }, context);

            return new LambdaReadings.Reading(bound, failed || bound is ErrorExpression);
        });
    }

    private static (T Bound, bool Failed) Run<T>(Func<T> trial, BuilderContext context)
    {
        T bound = default!;
        var withheld = context.Diagnostics.Withhold(() => bound = context.ProgramModel.Discarding(trial));
        var failed = withheld.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        withheld.Discard();

        return (bound, failed);
    }

    private static bool Produces(LambdaExpression lambda, IMistType returnType, TypeInterner interner)
    {
        var expected = ResultTarget(lambda, returnType);

        if(OptionalUnion.IsVoid(expected))
        {
            return true;
        }

        return Results(lambda).All(value => ConvertsResult(value, expected, interner));
    }

    private static bool ConvertsResult(Expression value, IMistType expected, TypeInterner interner)
    {
        if(value is SwitchExpression)
        {
            var leaves = ResultLeaves(value).ToList();
            if(leaves.All(leaf => leaf is TupleLiteralExpression))
            {
                return leaves.All(leaf => ConvertsResult(leaf, expected, interner));
            }
        }

        return value is ImplicitConversionExpression and not { Operator: null, AmbiguousOperators.Count: 0 }
            || (value.Type is not ErrorType && ConversionClassifier.IsImplicit(value.Type, expected, interner))
            || ConstantConversion.Fits(value, expected)
            || TupleLiteralConversion.Fits(value, expected, interner);
    }

    private static IMistType ResultTarget(LambdaExpression lambda, IMistType returnType)
    {
        return lambda.IsAsync ? TaskResult.Of(returnType) ?? returnType : returnType;
    }

    private static IEnumerable<Expression> Results(LambdaExpression lambda)
    {
        return lambda.Result is { } result
            ? [result]
            : LambdaBinder.Returns(lambda.Body!).Select(returned => returned.Value).OfType<Expression>();
    }

    private static IEnumerable<Expression> ResultLeaves(Expression result)
    {
        return result is SwitchExpression selection
            ? selection.Arms.SelectMany(arm => ResultLeaves(arm.Result))
            : [result];
    }
}
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// A constraint promises a signature, and which constructor answers it is each type argument's. Arguments that fit
/// some constraint as first bound select among the constraints as an ordinary call selects among constructors, though
/// a sized array drops its length to do so only where C# could not choose from them as emitted. Any others leave
/// the choice to C#, which makes it from the arguments as they are emitted, and binding one again can emit it
/// differently: an array literal takes another element type, and <c>void</c> turns from a type into absence. So those C# may take for some signature are passed as first bound, even where only C# can tell. Only when
/// it can take them for none are they bound again, each against the best signature's type or, where none is proven
/// best, against a type every candidate gives it. A call that holds an array literal is refused where no candidate
/// can be best. Where that takes reading an array literal as a flags value, <see cref="FlagsConstruction"/> chooses first.
/// </summary>
internal static class TypeParameterConstruction
{
    public static (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) Bind(
        TypeParameter parameter,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        return FlagsConstruction.Bind(parameter, argumentList, node, ctx, context, asWritten) ?? asWritten();

        (ArgumentBinder.BoundArguments Bound, OverloadChoice<Constructor> Choice) asWritten()
        {
            return BindAsWritten(parameter, argumentList, node, ctx, context);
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
        var choice = new OverloadChoice<Constructor> { Selected = null };

        if(!ConstructorConstraintSelection.Admits(parameter, arguments, context))
        {
            if(FlagsBinder.Retry(ctx, () => Retargeted(parameter, arguments, bound.WrittenRef, argumentList, ctx, context)) is not { } retargeted)
            {
                choice.FailureExpression = ConstructorConstraintSelection.Refuse(parameter, arguments, node, context.Diagnostics);
                return (bound, choice);
            }

            arguments = retargeted;
            choice = new OverloadChoice<Constructor> { Selected = null, IsLeftToCSharp = true };
        }
        else if(Selection(parameter, arguments, bound.WrittenRef, context) is { } selection)
        {
            if(selection is { Selected: null, Ambiguous.Count: 0 } && IsBeyondCSharp(parameter, arguments, context))
            {
                selection = Selection(parameter, arguments, bound.WrittenRef, context, erasesLengths: true)!;
            }

            if(selection.Ambiguous.Count > 0)
            {
                selection.FailureExpression = OverloadFailure.Retain(
                    selection, selection.Ambiguous, arguments, $"constructor '{parameter.Name}'", node, context.Diagnostics);
                return (bound with { Arguments = arguments }, selection);
            }

            choice = selection.Selected is null ? choice : selection;
        }

        return (bound with { Arguments = ArgumentBinder.Settle(arguments, choice.Selected?.ParametersList, choice.Substitution, ctx, context) }, choice);
    }

    private static OverloadChoice<Constructor>? Selection(
        TypeParameter parameter, IReadOnlyList<Expression> arguments, IReadOnlyList<bool> writtenRef, BuilderContext context, bool erasesLengths = false)
    {
        return arguments.Count == 0 || parameter.HasInvalidConstraints || writtenRef.Contains(true)
            || arguments.Any(argument => argument is SpreadExpression || PriorFailure.Of(argument))
                ? null
                : OverloadResolution.Select(
                    ConstructorConstraintSelection.Overloads(parameter), arguments, receiver: null, typeArguments: null,
                    context.ProgramModel.TypeInterner, constructTask: context.Resolver.ConstructTask,
                    erasesLengths: erasesLengths);
    }

    private static bool IsBeyondCSharp(TypeParameter parameter, IReadOnlyList<Expression> arguments, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var fitting = ConstructorConstraintSelection.Signatures(parameter).FindAll(signature =>
            signature.Count == arguments.Count && arguments.Zip(signature).All(pair => ConstructorConstraintSelection.Fits(pair.First, pair.Second, context)));

        return arguments.Any(argument => argument is MethodGroupExpression)
            || fitting.TrueForAll(signature => arguments.Zip(signature).Any(pair => EntersResult(pair.First, pair.Second)))
            || !fitting.Exists(signature => ConstraintSignatureOrder.MayBeBest(signature, fitting, arguments, interner));
    }

    private static bool EntersResult(Expression argument, IMistType target)
    {
        return ResultTypes.Of(target) is not null && ResultTypes.Of(argument.Type) is null;
    }

    private static IReadOnlyList<Expression>? Retargeted(
        TypeParameter parameter,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool> writtenRef,
        ArgumentListNode? argumentList,
        BindingContext ctx,
        BuilderContext context)
    {
        if(argumentList is null || arguments.Any(PriorFailure.Of))
        {
            return null;
        }

        var interner = context.ProgramModel.TypeInterner;
        var written = Written(arguments, argumentList);
        var sameLength = ConstructorConstraintSelection.Signatures(parameter).FindAll(signature => signature.Count == arguments.Count);
        var candidates = sameLength
            .ConvertAll(signature => (Signature: signature, Reach: Weakest(signature.Select((target, i) => reachOf(i, target)))))
            .FindAll(candidate => candidate.Reach != Reach.None);
        var fitting = candidates.FindAll(candidate => candidate.Reach == Reach.Proven).ConvertAll(candidate => candidate.Signature);

        if(fitting.Count == 0)
        {
            return null;
        }

        var standing = sameLength.FindAll(signature => signature.Select((target, i) => standsFor(i, target)).All(stands => stands));

        if(standing.Count > 0)
        {
            return isRefusedForItsArray(standing, fitting.FindAll(standing.Contains)) ? null : [.. arguments.Select((argument, i) =>
                standing.TrueForAll(signature => ConstraintSignatureOrder.IsSame(signature[i], standing[0][i], interner))
                    ? entering(i, standing[0][i])
                    : argument)];
        }

        var signatures = candidates.ConvertAll(candidate => candidate.Signature);

        if(ConstraintSignatureOrder.Best(signatures, arguments, interner) is { } best && fitting.Contains(best))
        {
            return [.. arguments.Select((_, i) => boundAgainst(i, best[i]))];
        }

        if(isRefusedForItsArray(signatures, fitting))
        {
            return null;
        }

        return [.. arguments.Select((argument, i) =>
            signatures.TrueForAll(signature => ConstraintSignatureOrder.IsSame(signature[i], fitting[0][i], interner))
                ? boundAgainst(i, fitting[0][i])
                : argument)];

        bool isRefusedForItsArray(List<IReadOnlyList<IMistType>> competing, List<IReadOnlyList<IMistType>> proven)
        {
            return arguments.Any(argument => HoldsArray(argument, interner))
                && !competing.Exists(signature => ConstraintSignatureOrder.MayBeBest(signature, proven, arguments, interner));
        }

        bool standsFor(int i, IMistType target)
        {
            return writtenRef[i] || arguments[i] is MethodGroupExpression
                ? ConstructorConstraintSelection.Fits(arguments[i], target, context)
                : ReachOf(arguments[i], target, interner) != Reach.None;
        }

        Reach reachOf(int i, IMistType target)
        {
            return ConstructorConstraintSelection.Fits(arguments[i], target, context) ? Reach.Proven
                : writtenRef[i] || arguments[i] is MethodGroupExpression ? Reach.None
                : ReachOf(written[i], target, ctx, context);
        }

        Expression boundAgainst(int i, IMistType target)
        {
            return ConstructorConstraintSelection.Fits(arguments[i], target, context)
                ? entering(i, target)
                : Trial(written[i], target, ctx, context, keep: true).Bound;
        }

        Expression entering(int i, IMistType target)
        {
            return arguments[i] switch
            {
                MethodGroupExpression group => MethodGroupConversion.SettleArgument(group, target, context, ctx.Scope),
                var argument when !writtenRef[i] && EntersResult(argument, target) =>
                    ImplicitConversions.At(argument, target, interner, (ctx.Scope, context)),
                var argument => argument,
            };
        }
    }

    private static bool HoldsArray(Expression value, TypeInterner interner)
    {
        return value is ArrayLiteralExpression || Parts(value, value.Type, interner).Any(part => HoldsArray(part.Value, interner));
    }

    private static List<ExpressionNode> Written(IReadOnlyList<Expression> arguments, ArgumentListNode argumentList)
    {
        var expressions = argumentList.GetAllExpressions();
        var index = -1;

        return [.. arguments.Select((argument, i) =>
        {
            var continuesSpread = i > 0 && ReferenceEquals(argument.Node, arguments[i - 1].Node);
            return expressions[continuesSpread ? index : ++index];
        })];
    }

    private static Reach ReachOf(ExpressionNode expression, IMistType target, BindingContext ctx, BuilderContext context)
    {
        var (bound, failed) = Trial(expression, target, ctx, context, keep: false);

        return failed || PriorFailure.Of(bound) ? Reach.None : ReachOf(bound, target, context.ProgramModel.TypeInterner);
    }

    private static Reach ReachOf(Expression value, IMistType target, TypeInterner interner)
    {
        if(Assignability.Boxing(value.Type, target, interner) is not null || FlagsConstruction.IsCombination(value, target, interner))
        {
            return Reach.None;
        }

        var parts = Weakest(Parts(value, target, interner).Select(part => ReachOf(part.Value, part.Target, interner)));

        if(Assignability.Judge(value, target, interner) is null)
        {
            return parts;
        }

        if(ConversionClassifier.Normalized(target, interner) is ConstructedType written && EmittedType.NullableValue(written) is { } held)
        {
            return ReachOf(value, held, interner) == Reach.None ? Reach.None : Reach.Unproven;
        }

        if(value is LambdaExpression && ContextualLambdaTarget.IsGeneralUnion(target, interner))
        {
            return Reach.None;
        }

        return parts != Reach.None && (ReachesByParts(value, target, interner) || UnprovenConversion.MayExist(value, target, interner))
            ? Reach.Unproven
            : Reach.None;
    }

    private static bool ReachesByParts(Expression value, IMistType target, TypeInterner interner)
    {
        return value switch
        {
            SwitchExpression selection => selection.Arms.All(arm => reaches(arm.Result, target)),
            TupleLiteralExpression tuple => ConversionClassifier.Normalized(target, interner) is UnionType union
                ? union.Constituents.Any(part => reaches(tuple, part))
                : EmittedType.Slots(tuple, target, interner) is not null,
            LambdaExpression { Type: IFunctionType natural } lambda => ContextualLambdaTarget.Of(target, interner) is { } shape
                && natural.ParameterTypes.Count == shape.ParameterTypes.Count
                && natural.ParameterTypes.Zip(shape.ParameterTypes).All(pair => ConstraintSignatureOrder.IsSame(pair.First, pair.Second, interner))
                && ResultsReach(lambda, shape.ReturnType, interner),
            _ => false,
        };

        bool reaches(Expression part, IMistType slot)
        {
            return ReachOf(part, slot, interner) != Reach.None;
        }
    }

    private static bool ResultsReach(LambdaExpression lambda, IMistType target, TypeInterner interner)
    {
        if(OptionalUnion.IsVoid(target))
        {
            return lambda.Result is InvocationExpression or NewExpression or AssignmentExpression or CompoundAssignmentExpression;
        }

        var result = lambda.IsAsync ? TaskResult.Of(target) ?? target : target;
        var values = lambda.Body is { } body ? LambdaBinder.Returns(body).Select(returned => returned.Value) : [lambda.Result];

        return values.OfType<Expression>().All(value => ReachOf(value, result, interner) != Reach.None
            && (ResultTypes.Of(result) is null || ResultTypes.Of(value.Type) is not null));
    }

    private static Reach Weakest(IEnumerable<Reach> reaches)
    {
        return reaches.Append(Reach.Proven).Min();
    }

    internal static IEnumerable<(Expression Value, IMistType Target)> Parts(Expression value, IMistType target, TypeInterner interner)
    {
        return value switch
        {
            TupleLiteralExpression tuple => EmittedType.Slots(tuple, target, interner) is { } slots ? tuple.Elements.Zip(slots) : [],
            LambdaExpression { Body: { } body } => LambdaBinder.Returns(body).SelectMany(targets),
            LambdaExpression or ArrayLiteralExpression or FlagsLiteralExpression or SwitchExpression or CoalesceExpression => targets(value),
            _ => [],
        };

        IEnumerable<(Expression, IMistType)> targets(object node)
        {
            return ValueTargets.Of(node, interner).Where(pair => pair.Value is not null).Select(pair => (pair.Value!, pair.To));
        }
    }

    private static (Expression Bound, bool Failed) Trial(
        ExpressionNode expression, IMistType target, BindingContext ctx, BuilderContext context, bool keep)
    {
        Expression bound = null!;
        var enclosing = ctx.Scope;
        ctx.Scope = new BodyScope(enclosing);
        var withheld = context.Diagnostics.Withhold(() => bound = keep ? bind() : context.ProgramModel.Discarding(bind));
        ctx.Scope = enclosing;
        var failed = withheld.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        withheld.Discard();

        return (bound, failed);

        Expression bind()
        {
            return ImplicitConversions.At(
                ContextualExpressionTrials.BindAgainst(new UnboundContextualExpression(expression), target, ctx, context),
                target, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        }
    }

    private enum Reach
    {
        None,
        Unproven,
        Proven,
    }
}
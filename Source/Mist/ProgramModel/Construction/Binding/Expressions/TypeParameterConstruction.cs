using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
            if(FlagsBinder.Retry(ctx, () => Retargeted(parameter, bound, ctx, context)) is not { } retargeted)
            {
                choice.FailureExpression = ConstructorConstraintSelection.Refuse(parameter, arguments, node, context.Diagnostics);
                return (bound, choice);
            }

            arguments = retargeted;
            choice = new OverloadChoice<Constructor> { Selected = null, IsLeftToCSharp = true };
        }
        else if(ctx.Enums.Choose(arguments, context,
            () => Selection(parameter, arguments, bound.WrittenRef, context, readsEnums: !ctx.Enums.IsWithheld), chosen => chosen ?? choice) is { } selection)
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
        TypeParameter parameter, IReadOnlyList<Expression> arguments, IReadOnlyList<bool> writtenRef, BuilderContext context, bool erasesLengths = false, bool readsEnums = false)
    {
        return arguments.Count == 0 || parameter.HasInvalidConstraints || writtenRef.Contains(true)
            || arguments.Any(argument => argument is SpreadExpression || PriorFailure.Of(argument))
                ? null
                : OverloadResolution.Select(
                    ConstructorConstraintSelection.Overloads(parameter), arguments, receiver: null, typeArguments: null,
                    context.ProgramModel.TypeInterner, constructTask: context.Resolver.ConstructTask,
                    erasesLengths: erasesLengths, readsEnums: readsEnums);
    }

    private static bool IsBeyondCSharp(TypeParameter parameter, IReadOnlyList<Expression> arguments, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var fitting = ConstructorConstraintSelection.Signatures(parameter).FindAll(signature =>
            signature.Count == arguments.Count && arguments.Zip(signature).All(pair => ConstructorConstraintSelection.Fits(pair.First, pair.Second, context)));

        var emitted = EmittedArgument.Describe(arguments, interner);
        return arguments.Any(argument => argument is MethodGroupExpression)
            || fitting.TrueForAll(signature => arguments.Zip(signature).Any(pair => EntersResult(pair.First, pair.Second)))
            || !fitting.Exists(signature => ConstraintSignatureOrder.MayBeBest(signature, fitting, emitted, interner));
    }

    private static bool EntersResult(Expression argument, IMistType target)
    {
        return ResultTypes.Of(target) is not null && ResultTypes.Of(argument.Type) is null;
    }

    private static IReadOnlyList<Expression>? Retargeted(
        TypeParameter parameter,
        ArgumentBinder.BoundArguments bound,
        BindingContext ctx,
        BuilderContext context)
    {
        var (arguments, writtenRef, _) = bound;

        if(arguments.Any(PriorFailure.Of))
        {
            return null;
        }

        var interner = context.ProgramModel.TypeInterner;
        var emitted = EmittedArgument.Describe(arguments, interner);
        var checks = arguments.Select(_ => new Dictionary<IMistType, ArgumentCheck>(ReferenceEqualityComparer.Instance)).ToArray();
        var sameLength = ConstructorConstraintSelection.Signatures(parameter).FindAll(signature => signature.Count == arguments.Count);
        var candidates = sameLength.ConvertAll(signature => (Signature: signature,
            Reach: ConversionEvidence.Weakest(signature.Select((target, i) => check(i, target).Targeted))))
            .FindAll(candidate => candidate.Reach.CanPass);
        var fitting = candidates.FindAll(candidate => candidate.Reach.IsProven).ConvertAll(candidate => candidate.Signature);

        if(fitting.Count == 0)
        {
            return null;
        }

        var standing = sameLength.FindAll(signature => signature.Select((target, i) => stands(i, target)).All(canPass => canPass));

        if(standing.Count > 0)
        {
            return isRefusedForItsArray(standing, fitting.FindAll(standing.Contains)) ? null : [.. arguments.Select((argument, i) =>
                standing.TrueForAll(signature => EmittedConversion.SameTarget(signature[i], standing[0][i], interner))
                    ? entering(i, standing[0][i])
                    : argument)];
        }

        var signatures = candidates.ConvertAll(candidate => candidate.Signature);

        if(ConstraintSignatureOrder.Best(signatures, emitted, interner) is { } best && fitting.Contains(best))
        {
            return [.. arguments.Select((_, i) => boundAgainst(i, best[i]))];
        }

        if(isRefusedForItsArray(signatures, fitting))
        {
            return null;
        }

        return [.. arguments.Select((argument, i) =>
            signatures.TrueForAll(signature => EmittedConversion.SameTarget(signature[i], fitting[0][i], interner))
                ? boundAgainst(i, fitting[0][i])
                : argument)];

        bool isRefusedForItsArray(List<IReadOnlyList<IMistType>> competing, List<IReadOnlyList<IMistType>> proven)
        {
            return emitted.Any(argument => argument.Contains<ArrayLiteralExpression>())
                && !competing.Exists(signature => ConstraintSignatureOrder.MayBeBest(signature, proven, emitted, interner));
        }

        ArgumentCheck check(int i, IMistType target)
        {
            if(!checks[i].TryGetValue(target, out var result))
            {
                var fits = ConstructorConstraintSelection.Fits(arguments[i], target, context);
                var fixedArgument = writtenRef[i] || arguments[i] is MethodGroupExpression;
                var targeted = fits ? ConversionEvidence.Proven(ConversionReason.Assignable)
                    : fixedArgument ? ConversionEvidence.Impossible(ConversionReason.FixedArgument)
                    : trial(i, target);
                result = new ArgumentCheck(fits, targeted);
                checks[i].Add(target, result);
            }

            return result;
        }

        bool stands(int i, IMistType target)
        {
            return writtenRef[i] || arguments[i] is MethodGroupExpression
                ? check(i, target).Fits
                : emitted[i].To(target).CanPass;
        }

        ConversionEvidence trial(int i, IMistType target)
        {
            var (value, failed) = Trial(bound.Written[i], target, ctx, context, keep: false);

            return failed || PriorFailure.Of(value)
                ? ConversionEvidence.Impossible(ConversionReason.BindingFailure)
                : new EmittedArgument(value, interner).To(target);
        }

        Expression boundAgainst(int i, IMistType target)
        {
            return check(i, target).Fits
                ? entering(i, target)
                : Trial(bound.Written[i], target, ctx, context, keep: true).Bound;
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

    private readonly record struct ArgumentCheck(bool Fits, ConversionEvidence Targeted);
}
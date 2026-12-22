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
/// The choice names no constructor: a constraint promises a signature, and which constructor answers it is each
/// type argument's. Arguments keep their natural types wherever a signature accepts those, and only the ones it
/// does not are bound again against it, as an ordinary constructor's parameter would have bound them. A signature
/// counts against the others even where only C# can tell whether it takes the arguments, so where none is proven
/// best the choice is C#'s, and an argument is bound again only against a type every candidate gives it. A call
/// that holds an array literal is refused instead where no candidate can be best, since its written element type
/// fixes no signature.
/// </summary>
internal static class TypeParameterConstruction
{
    public static (IReadOnlyList<Expression> Arguments, IReadOnlyList<bool> WrittenRef, OverloadChoice<Constructor> Choice) Bind(
        TypeParameter parameter,
        ArgumentListNode? argumentList,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        var (arguments, writtenRef) = ArgumentBinder.Bind(argumentList, new List<Constructor>(), ctx, context);
        var choice = new OverloadChoice<Constructor> { Selected = null };

        if(!ConstructorConstraintSelection.Admits(parameter, arguments, context.ProgramModel.TypeInterner))
        {
            if(Retargeted(parameter, arguments, writtenRef, argumentList, ctx, context) is not { } retargeted)
            {
                choice.FailureExpression = ConstructorConstraintSelection.Refuse(parameter, arguments, node, context.Diagnostics);
                return (arguments, writtenRef, choice);
            }

            arguments = retargeted.Arguments;
            choice = new OverloadChoice<Constructor> { Selected = null, IsLeftToCSharp = retargeted.IsLeftToCSharp };
        }

        return (ArgumentBinder.Settle(arguments, null, choice.Substitution, ctx, context), writtenRef, choice);
    }

    private static (IReadOnlyList<Expression> Arguments, bool IsLeftToCSharp)? Retargeted(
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
        var candidates = ConstructorConstraintSelection.Signatures(parameter)
            .FindAll(signature => signature.Count == arguments.Count)
            .ConvertAll(signature => (Signature: signature, Reach: Weakest(signature.Select((target, i) => reachOf(i, target)))))
            .FindAll(candidate => candidate.Reach != Reach.None);
        var fitting = candidates.FindAll(candidate => candidate.Reach == Reach.Proven).ConvertAll(candidate => candidate.Signature);

        if(fitting.Count == 0)
        {
            return null;
        }

        var signatures = candidates.ConvertAll(candidate => candidate.Signature);

        if(ConstraintSignatureOrder.Best(signatures, arguments, interner) is { } best && fitting.Contains(best))
        {
            return ([.. arguments.Select((_, i) => boundAgainst(i, best[i]))], false);
        }

        if(arguments.Any(argument => HoldsArray(argument, interner))
            && !signatures.Exists(signature => ConstraintSignatureOrder.MayBeBest(signature, fitting, arguments, interner)))
        {
            return null;
        }

        return ([.. arguments.Select((argument, i) =>
            signatures.TrueForAll(signature => ConstraintSignatureOrder.IsSame(signature[i], fitting[0][i], interner))
                ? boundAgainst(i, fitting[0][i])
                : argument)], true);

        Reach reachOf(int i, IMistType target)
        {
            return ConstructorConstraintSelection.Fits(arguments[i], target, interner) ? Reach.Proven
                : writtenRef[i] ? Reach.None
                : ReachOf(written[i], target, ctx, context);
        }

        Expression boundAgainst(int i, IMistType target)
        {
            return ConstructorConstraintSelection.Fits(arguments[i], target, interner)
                ? arguments[i]
                : Trial(written[i], target, ctx, context, keep: true).Bound;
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
        if(Assignability.Boxing(value.Type, target, interner) is not null)
        {
            return Reach.None;
        }

        var parts = Weakest(Parts(value, target, interner).Select(part => ReachOf(part.Value, part.Target, interner)));

        if(Assignability.Judge(value, target, interner) is null)
        {
            return parts;
        }

        var armsMayReach = value is SwitchExpression selection && selection.Arms.All(arm => ReachOf(arm.Result, target, interner) != Reach.None);

        return parts != Reach.None && (armsMayReach || UnprovenConversion.MayExist(value, target, interner)) ? Reach.Unproven : Reach.None;
    }

    private static Reach Weakest(IEnumerable<Reach> reaches)
    {
        return reaches.Append(Reach.Proven).Min();
    }

    private static IEnumerable<(Expression Value, IMistType Target)> Parts(Expression value, IMistType target, TypeInterner interner)
    {
        return value switch
        {
            TupleLiteralExpression tuple => TupleLiteralConversion.Slots(tuple, target, interner) is { } slots ? tuple.Elements.Zip(slots) : [],
            LambdaExpression { Body: { } body } => LambdaBinder.Returns(body).SelectMany(targets),
            LambdaExpression or ArrayLiteralExpression or SwitchExpression or CoalesceExpression => targets(value),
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
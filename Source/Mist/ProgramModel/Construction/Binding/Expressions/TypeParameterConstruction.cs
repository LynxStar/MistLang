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
/// does not are bound again against it, as an ordinary constructor's parameter would have bound them. Where no
/// fitting signature is the narrowest, C# still chooses for a lambda or a switch, whose emitted form takes the
/// slot's type, but cannot for an array, whose element type is already written, so an array is refused.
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

            arguments = retargeted;
        }

        return (ArgumentBinder.Settle(arguments, null, choice.Substitution, ctx, context), writtenRef, choice);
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
        var fitting = ConstructorConstraintSelection.Signatures(parameter).FindAll(signature =>
            signature.Count == arguments.Count
            && Enumerable.Range(0, signature.Count).All(i => ConstructorConstraintSelection.Fits(arguments[i], signature[i], interner)
                || (!writtenRef[i] && Reaches(written[i], signature[i], ctx, context))));

        if(fitting.Count == 0)
        {
            return null;
        }

        var preferred = fitting.Find(signature => fitting.TrueForAll(other => ReferenceEquals(signature, other)
            || signature.Zip(other).All(pair => IsNarrower(pair.First, pair.Second, interner))));

        if(preferred is null)
        {
            return arguments.Any(argument => HoldsArray(argument, interner)) ? null : arguments;
        }

        return [.. arguments.Select((argument, i) => ConstructorConstraintSelection.Fits(argument, preferred[i], interner)
            ? argument
            : Trial(written[i], preferred[i], ctx, context, keep: true).Bound)];
    }

    private static bool IsNarrower(IMistType left, IMistType right, TypeInterner interner)
    {
        return ConversionRelation.IsWithin(left, right)
            || (LiteralBinder.ArrayElementType(left) is { } leftElement && LiteralBinder.ArrayElementType(right) is { } rightElement
                && IsNarrower(leftElement, rightElement, interner))
            || (ContextualLambdaTarget.Of(left, interner) is { } leftShape && ContextualLambdaTarget.Of(right, interner) is { } rightShape
                && IsNarrower(leftShape.ReturnType, rightShape.ReturnType, interner));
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

    private static bool Reaches(ExpressionNode expression, IMistType target, BindingContext ctx, BuilderContext context)
    {
        var (bound, failed) = Trial(expression, target, ctx, context, keep: false);

        return !failed && !PriorFailure.Of(bound) && Reaches(bound, target, context.ProgramModel.TypeInterner);
    }

    private static bool Reaches(Expression value, IMistType target, TypeInterner interner)
    {
        return Assignability.Judge(value, target, interner) is null
            && Assignability.Boxing(value.Type, target, interner) is null
            && Parts(value, target, interner).All(part => Reaches(part.Value, part.Target, interner));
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
}
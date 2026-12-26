using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// An array literal given to several overloads, which is an array of its own elements' type where one of them
/// takes that, and otherwise takes its element type from the parameter it is chosen for. Only a choice that finds
/// nothing is made again that way, so a call answered without it keeps its answer.
/// </summary>
internal static class ArrayArguments
{
    internal static bool AwaitsElementType(ExpressionNode expression)
    {
        return Written(expression) is { } literal && literal.GetElements().Any(element => ArgumentBinder.NeedsTarget(element)
            || (element is LambdaFormExpressionNode { Lambda: { } lambda } && LambdaBinder.NeedsParameterTypes(lambda))
            || AwaitsElementType(element));
    }

    internal static Expression? Bind(ExpressionNode expression, BindingContext ctx, BuilderContext context)
    {
        return Written(expression) is { } literal ? LiteralBinder.BindArrayLiteral(literal, ctx, context, mayLackType: true) : null;
    }

    internal static (IReadOnlyList<Expression> Arguments, OverloadChoice<T> Choice) Choose<T>(
        IReadOnlyList<Expression> arguments, ArgumentListNode? written, BindingContext ctx, BuilderContext context,
        Func<IReadOnlyList<Expression>, bool, OverloadChoice<T>> select)
        where T : class, IOverload
    {
        return ctx.Enums.Choose(arguments, context, () => ChooseForm(arguments, written, ctx, context, select), chosen => chosen.Choice);
    }

    private static (IReadOnlyList<Expression> Arguments, OverloadChoice<T> Choice) ChooseForm<T>(
        IReadOnlyList<Expression> arguments, ArgumentListNode? written, BindingContext ctx, BuilderContext context,
        Func<IReadOnlyList<Expression>, bool, OverloadChoice<T>> select)
        where T : class, IOverload
    {
        (arguments, var choice) = FlagsBinder.Choose(arguments, written, ctx, context, tried => select(tried, false));

        if(IsUnanswered(choice) && arguments.Any(IsNonEmpty) && !arguments.Any(PriorFailure.Of))
        {
            var again = ctx.Flags.Withhold(() => select(arguments, true)).Result;
            choice = IsUnanswered(again) ? choice : again;
        }

        return choice.Selected is null ? ([.. arguments.Select(argument => Refused(argument, choice, ctx, context))], choice) : (arguments, choice);
    }

    internal static Expression Settle(
        ArrayLiteralExpression literal, IReadOnlyList<IMistType> targets, BindingContext ctx, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;

        foreach(var target in targets)
        {
            if(!ArrayLiteralConversion.IsNeeded(literal, target, interner))
            {
                return literal;
            }

            if(ArrayLiteralConversion.Fits(literal, target, interner))
            {
                return ArrayLiteralConversion.At(literal, target, interner, (ctx.Scope, context));
            }
        }

        return Typed(literal, context);
    }

    internal static bool IsUnanswered<T>(OverloadChoice<T> choice)
        where T : class, IOverload
    {
        return choice.Selected is null && choice.Ambiguous.Count == 0;
    }

    internal static bool IsNonEmpty(Expression argument)
    {
        return argument is ArrayLiteralExpression { Elements.Count: > 0 };
    }

    private static Expression Refused<T>(Expression argument, OverloadChoice<T> choice, BindingContext ctx, BuilderContext context)
        where T : class, IOverload
    {
        return argument switch
        {
            ArrayLiteralExpression literal => Typed(literal, context),
            UnboundContextualExpression deferred when IsUnanswered(choice) && AwaitsElementType(deferred.Syntax) =>
                ContextualExpressionTrials.BindAgainst(deferred, null, ctx, context),
            _ => argument,
        };
    }

    private static Expression Typed(ArrayLiteralExpression literal, BuilderContext context)
    {
        if(!literal.HasNoCommonType)
        {
            return literal;
        }

        var elements = literal.Elements.Select(element => element is ArrayLiteralExpression nested ? Typed(nested, context) : element).ToList();

        if(!elements.Exists(PriorFailure.Of))
        {
            LiteralBinder.ReportNoCommonType(elements, literal.Node, context);
        }

        return new ErrorExpression(literal.Node, elements);
    }

    private static ArrayLiteralExpressionPrimaryNode? Written(ExpressionNode expression)
    {
        return ArgumentBinder.PrimaryOf(ArgumentBinder.Unparenthesized(expression)) as ArrayLiteralExpressionPrimaryNode is { Elements: not null } literal
            ? literal
            : null;
    }
}
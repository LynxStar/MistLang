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
        return ArrayLiteralTrials.AwaitsElementType(expression, ArrayLiteralSyntax.Instance);
    }

    internal static Expression? Bind(ExpressionNode expression, BindingContext ctx, BuilderContext context)
    {
        return ArrayLiteralTrials.Written(expression, ArrayLiteralSyntax.Instance) is { } literal
            ? LiteralBinder.BindArrayLiteral(literal, ctx, context, mayLackType: true)
            : null;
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
        (arguments, var first) = FlagsBinder.Choose(arguments, written, ctx, context, tried => select(tried, false));

        var facts = new ArrayLiteralFacts(context.ProgramModel.TypeInterner);
        var call = (Call<T>)ArrayLiteralTrials.Choose(new Call<T>(arguments, first, ctx, select), facts);
        return call.Selected ? (arguments, call.Choice) : ([.. arguments.Select(recovered)], call.Choice);

        Expression recovered(Expression argument, int index)
        {
            return ArrayLiteralTrials.Recovery(call, index, facts) switch
            {
                ArrayLiteralRecovery.Type => (Expression)ArrayLiteralTargeting.Typed(argument, facts, new ArrayLiteralBuilder(ctx.Scope, context)),
                ArrayLiteralRecovery.Bind => ContextualExpressionTrials.BindAgainst((UnboundContextualExpression)argument, null, ctx, context),
                _ => argument,
            };
        }
    }

    internal static Expression Settle(
        ArrayLiteralExpression literal, IMistType? target, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ArrayLiteralTargeting.Settle(
            literal, target, new ArrayLiteralFacts(context.ProgramModel.TypeInterner), new ArrayLiteralBuilder(ctx.Scope, context));
    }

    internal static bool IsUnanswered<T>(OverloadChoice<T> choice)
        where T : class, IOverload
    {
        return ArrayLiteralTrials.IsUnanswered(choice.Selected is not null, choice.Ambiguous.Count > 0);
    }

    internal static bool IsNonEmpty(Expression argument)
    {
        return ArrayLiteralTrials.IsNonEmpty(ArrayLiteralFacts.ElementsOf(argument));
    }

    private sealed class Call<T>(
        IReadOnlyList<Expression> arguments, OverloadChoice<T> choice, BindingContext ctx,
        Func<IReadOnlyList<Expression>, bool, OverloadChoice<T>> select) : IArrayLiteralCall
        where T : class, IOverload
    {
        public OverloadChoice<T> Choice => choice;

        public bool Selected => choice.Selected is not null;

        public bool Ambiguous => choice.Ambiguous.Count > 0;

        public IReadOnlyList<IFailureValue> Arguments => arguments;

        public bool AwaitsElements(int argument)
        {
            return arguments[argument] is UnboundContextualExpression deferred && AwaitsElementType(deferred.Syntax);
        }

        public IArrayLiteralCall Retyped()
        {
            return new Call<T>(arguments, ctx.Flags.Withhold(() => select(arguments, true)).Result, ctx, select);
        }
    }
}
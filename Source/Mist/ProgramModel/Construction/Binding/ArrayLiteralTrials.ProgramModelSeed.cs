using Mist.Generated;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ArrayLiteralRecovery
{
    Keep,
    Type,
    Bind
}

internal interface IArrayLiteralSyntax
{
    ArrayLiteralExpressionPrimaryNode? Literal(ExpressionNode expression);
    bool NeedsTarget(ExpressionNode expression);
    bool NeedsParameterTypes(LambdaExpressionNode lambda);
}

internal interface IArrayLiteralCall
{
    bool Selected { get; }
    bool Ambiguous { get; }
    IReadOnlyList<IFailureValue> Arguments { get; }
    bool AwaitsElements(int argument);
    IArrayLiteralCall Retyped();
}

internal static class ArrayLiteralTrials
{
    public static ArrayLiteralExpressionPrimaryNode? Written(ExpressionNode expression, IArrayLiteralSyntax syntax)
    {
        if(syntax.Literal(expression) is ArrayLiteralExpressionPrimaryNode literal && literal.Elements is not null)
        {
            return literal;
        }

        return null;
    }

    public static bool AwaitsElementType(ExpressionNode expression, IArrayLiteralSyntax syntax)
    {
        if(syntax.Literal(expression) is ArrayLiteralExpressionPrimaryNode literal && literal.Elements is { } list)
        {
            if(AwaitsTarget(list.First, syntax))
            {
                return true;
            }

            foreach(var element in list.Expressions)
            {
                if(AwaitsTarget(element, syntax))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool AwaitsTarget(ExpressionNode element, IArrayLiteralSyntax syntax)
    {
        if(syntax.NeedsTarget(element))
        {
            return true;
        }

        if(element is LambdaFormExpressionNode form && form.Lambda is { } lambda && syntax.NeedsParameterTypes(lambda))
        {
            return true;
        }

        return AwaitsElementType(element, syntax);
    }

    public static bool IsUnanswered(bool selected, bool ambiguous)
    {
        return !selected && !ambiguous;
    }

    public static bool IsNonEmpty(IReadOnlyList<IFailureValue>? elements)
    {
        return elements is IReadOnlyList<IFailureValue> present && present.Count > 0;
    }

    public static IArrayLiteralCall Choose(IArrayLiteralCall first, IArrayLiteralFacts facts)
    {
        if(!Reopens(first, facts))
        {
            return first;
        }

        var again = first.Retyped();
        if(IsUnanswered(again.Selected, again.Ambiguous))
        {
            return first;
        }

        return again;
    }

    private static bool Reopens(IArrayLiteralCall call, IArrayLiteralFacts facts)
    {
        return IsUnanswered(call.Selected, call.Ambiguous) && HoldsElements(call.Arguments, facts) && !HoldsFailure(call.Arguments, facts);
    }

    private static bool HoldsElements(IReadOnlyList<IFailureValue> arguments, IArrayLiteralFacts facts)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(IsNonEmpty(facts.Elements(arguments[i])))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HoldsFailure(IReadOnlyList<IFailureValue> arguments, IArrayLiteralFacts facts)
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(facts.IsFailed(arguments[i]))
            {
                return true;
            }
        }

        return false;
    }

    public static ArrayLiteralRecovery Recovery(IArrayLiteralCall call, int argument, IArrayLiteralFacts facts)
    {
        if(call.Selected)
        {
            return ArrayLiteralRecovery.Keep;
        }

        if(facts.Elements(call.Arguments[argument]) is not null)
        {
            return ArrayLiteralRecovery.Type;
        }

        if(!call.Ambiguous && call.AwaitsElements(argument))
        {
            return ArrayLiteralRecovery.Bind;
        }

        return ArrayLiteralRecovery.Keep;
    }
}
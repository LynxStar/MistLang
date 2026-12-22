namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// A spread that filled no slot, its operand being an empty tuple, but that is evaluated all the same (variadics
/// Requirement 8.2): after the arguments ahead of <paramref name="Before"/> and before the one at it.
/// </summary>
internal readonly record struct EmptySpread(int Before, SpreadExpression Spread)
{
    public static IReadOnlyList<Expression> InOrder(IReadOnlyList<Expression> arguments, IReadOnlyList<EmptySpread> spreads)
    {
        return spreads.Count == 0 ? arguments : [.. Interleaved(arguments, spreads)];
    }

    private static IEnumerable<Expression> Interleaved(IReadOnlyList<Expression> arguments, IReadOnlyList<EmptySpread> spreads)
    {
        for(var i = 0; i <= arguments.Count; i++)
        {
            foreach(var empty in spreads.Where(empty => empty.Before == i))
            {
                yield return empty.Spread;
            }

            if(i < arguments.Count)
            {
                yield return arguments[i];
            }
        }
    }
}
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A fresh linear operand stays its full expression's until the operation that takes it runs, so a later
/// operand that throws or propagates leaves while its end is still owed. A selection is held at the leaf that was
/// chosen, never as a whole: a leaf that names a place stays its owner's, and holding it too would end it twice.
/// </summary>
internal static class HeldOperands
{
    public static IEnumerable<Expression> Of(object node)
    {
        return node switch
        {
            InvocationExpression invocation => OfCall(invocation),
            NewExpression creation
                => Held(creation.Arguments, i => LocalLifetimes.Hands(creation.Arguments, creation.Constructor?.ParametersList, i), InitializerExits.FollowArguments(creation))
                    .Concat(OfEntries(creation)),
            ArrayLiteralExpression literal
                => Held(literal.Elements, i => BorrowedElements.SelectLease(literal.ElementType, literal.Elements[i]) is null),
            TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } deconstruction when tuple.Elements.Count == deconstruction.Targets.Count
                => Held(tuple.Elements, i => deconstruction.Targets[i] is var target && LifetimeOwners.Owns(target.Type, target.IsRef, target.Ownership)),
            _ => [],
        };
    }

    private static IEnumerable<Expression> OfCall(InvocationExpression call)
    {
        var operands = OwnedReceivers.OperandsOf(call);
        var taken = operands.Count - call.Arguments.Count;
        return Held(operands, i => i < taken || LocalLifetimes.Hands(call.Arguments, call.Parameters, i - taken));
    }

    private static IEnumerable<Expression> OfEntries(NewExpression creation)
    {
        return creation.Initializer.Where(LocalLifetimes.Stores).SelectMany(entry => At([entry.Value], 0, InitializerExits.Follow(creation, entry)));
    }

    public static IEnumerable<Expression> At(IReadOnlyList<Expression> operands, int index, bool exitFollows = false)
    {
        if(!exitFollows && LocalLifetimes.Settled(operands, index) == index)
        {
            return [];
        }

        var taken = CloneCalls.Taken(operands[index]);
        return Operands.Unwrapped(taken) switch
        {
            SwitchExpression or CoalesceExpression => Operands.Selected(taken).SelectMany<Expression, Expression>(leaf =>
                PatternBindings.Temporary(leaf) ? [leaf] : leaf is LocalReferenceExpression ? PatternBindings.YieldedOwners(taken, leaf) : []),
            var whole => LocalLifetimes.IsTracked(whole.Type) && whole is NewExpression or CloneExpression
                or InvocationExpression { Signature.Modifiers.IsRef: not true, Method: not { ReturnsWholeLoan: true } } ? [whole] : [],
        };
    }

    private static IEnumerable<Expression> Held(IReadOnlyList<Expression> operands, Func<int, bool> taken, bool exitFollows = false)
    {
        return Enumerable.Range(0, operands.Count).Where(taken).SelectMany(i => At(operands, i, exitFollows));
    }
}
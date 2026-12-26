using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A fresh linear or relevant operand stays its full expression's until the operation that takes it runs, so a later
/// operand that throws or propagates leaves while its end is still owed. A selection is held at the leaf that was
/// chosen, never as a whole: a leaf that names a place stays its owner's, and holding it too would end it twice.
/// </summary>
internal static class HeldOperands
{
    public static IEnumerable<Expression> Of(object node)
    {
        var held = Taken(node).SelectMany(taken => At(taken.Operands, taken.Index, taken.ExitFollows, tuple: node is TupleDeconstructionStatement));
        return IndexHandoffs.Repeated(node) is null ? held : held.Where(operand => !IndexHandoffs.IsCopied(operand.Type));
    }

    /// <summary>
    /// The operands still held when a later operand can leave the statement. This is narrower than
    /// <see cref="LocalLifetimes.Settled"/>, which also waits for operators and field reads: those never leave, so a
    /// pure method that writes only them after a propagated payload never drops it. An initializer entry leaves an
    /// earlier operand behind only by propagating: that is tested before the object is built, and a throw comes after.
    /// </summary>
    public static IEnumerable<Expression> Exposed(object node, ProvenOffsets offsets)
    {
        var exposed = Taken(node).Where(taken => taken.ExitFollows || taken.Operands.Skip(taken.Index + 1).Any(later => StatementExits.CanLeave(later, offsets)))
            .Select(taken => taken.Operands[taken.Index]);

        return node is NewExpression { Initializer: { Count: > 0 } entries }
            && entries.ToList().FindLastIndex(StatementExits.Propagates) is >= 0 and var last
            ? exposed.Concat(entries.Take(last).Select(entry => entry.Value))
            : exposed;
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> Taken(object node)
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
                => Held(tuple.Elements, i => TakesElement(deconstruction.Targets[i], tuple.Elements[i])),
            _ when IndexHandoffs.Repeated(node) is { } repeated => IndexHandoffs.IsCopied(repeated.Index.Type) ? [] : [([repeated.Index], 0, true)],
            _ => Held(IndexHandoffs.OperandsOf(node), i => i == 0),
        };
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> OfCall(InvocationExpression call)
    {
        var operands = OwnedReceivers.OperandsOf(call);
        var taken = operands.Count - call.Arguments.Count;
        return Held(operands, i => i < taken || LocalLifetimes.Hands(call.Arguments, call.Parameters, i - taken));
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> OfEntries(NewExpression creation)
    {
        return creation.Initializer.Where(LocalLifetimes.Stores)
            .Select(entry => ((IReadOnlyList<Expression>)[entry.Value], 0, InitializerExits.Follow(creation, entry)));
    }

    public static IEnumerable<Expression> At(IReadOnlyList<Expression> operands, int index, bool exitFollows = false, bool tuple = false)
    {
        if(!exitFollows && LocalLifetimes.Settled(operands, index) == index)
        {
            return [];
        }

        return tuple && LocalLifetimes.IsRelevant(operands[index].Type)
            ? ElementLeaves(operands[index]).Where(IsFreshElement)
            : HeldValue(Operands.Unwrapped(CloneCalls.Taken(operands[index])));
    }

    private static IEnumerable<Expression> HeldValue(Expression value, Expression? selection = null)
    {
        return value switch
        {
            ResultConstructionExpression or ResultIdentityExpression when LocalLifetimes.IsTracked(value.Type) || LocalLifetimes.IsRelevant(value.Type)
                => HeldValue(LocalLifetimes.Peeled(value), selection),
            SwitchExpression or CoalesceExpression => Operands.Selected(value).SelectMany(leaf => HeldValue(leaf, value)),
            _ when selection is not null => HeldLeaf(selection, value),
            var whole => (LocalLifetimes.IsTracked(whole.Type) && whole is NewExpression or CloneExpression or ArrayLiteralExpression
                or InvocationExpression { Signature.Modifiers.IsRef: not true, Method: not { ReturnsWholeLoan: true } }) || IsFreshRelevant(whole) ? [whole] : [],
        };
    }

    public static bool TakesElement(LocalVariable target, Expression element)
    {
        return LifetimeOwners.Owns(target.Type, target.IsRef, target.Ownership)
            || (!target.IsRef && target.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                && LocalLifetimes.IsRelevant(target.Type) && ElementLeaves(element).Any(IsFreshElement));
    }

    internal static IEnumerable<Expression> ElementLeaves(Expression element)
    {
        var value = LocalLifetimes.Peeled(element);
        return value switch
        {
            SwitchExpression or CoalesceExpression => Operands.Selected(value).SelectMany(ElementLeaves),
            ResultPropagationExpression propagation when LocalLifetimes.Peeled(propagation.Operand) is SwitchExpression or CoalesceExpression
                => ElementLeaves(propagation.Operand),
            var leaf => [leaf],
        };
    }

    internal static bool IsFreshElement(Expression leaf)
    {
        return leaf is ResultPropagationExpression propagation
            ? IsFreshElement(LocalLifetimes.Peeled(propagation.Operand))
            : IsFreshRelevant(leaf);
    }

    private static bool IsFreshRelevant(Expression operand)
    {
        return LocalLifetimes.EntersRelevant(operand.Type) && (EndedValues.IsTemporary(operand) || operand is ArrayLiteralExpression or DefaultExpression);
    }

    private static IEnumerable<Expression> HeldLeaf(Expression selection, Expression leaf)
    {
        if(PatternBindings.Temporary(leaf) || (leaf is ArrayLiteralExpression && LocalLifetimes.IsTracked(leaf.Type)) || IsFreshRelevant(leaf))
        {
            return [leaf];
        }

        return leaf is LocalReferenceExpression ? PatternBindings.YieldedOwners(selection, leaf) : [];
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> Held(
        IReadOnlyList<Expression> operands, Func<int, bool> taken, bool exitFollows = false)
    {
        return Enumerable.Range(0, operands.Count).Where(taken).Select(i => (operands, i, exitFollows));
    }
}
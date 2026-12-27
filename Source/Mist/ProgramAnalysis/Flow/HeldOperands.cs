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
    public static IEnumerable<Expression> Of(FlowGraphs flowGraphs, object node)
    {
        var held = Taken(flowGraphs, node).SelectMany(taken => At(flowGraphs, taken.Operands, taken.Index, taken.ExitFollows, tuple: node is TupleDeconstructionStatement));
        return IndexHandoffs.Repeated(flowGraphs, node) is null ? held : held.Where(operand => !IndexHandoffs.IsCopied(operand.Type));
    }

    /// <summary>
    /// The operands still held when a later operand can leave the statement. This is narrower than
    /// <see cref="LocalLifetimes.Settled"/>, which also waits for operators and field reads: those never leave, so a
    /// pure method that writes only them after a propagated payload never drops it. An initializer entry leaves an
    /// earlier operand behind only by propagating: that is tested before the object is built, and a throw comes after.
    /// </summary>
    public static IEnumerable<Expression> Exposed(FlowGraphs flowGraphs, object node, ProvenOffsets offsets)
    {
        var exposed = Taken(flowGraphs, node).Where(taken => taken.ExitFollows || taken.Operands.Skip(taken.Index + 1).Any(later => StatementExits.CanLeave(flowGraphs, later, offsets)))
            .Select(taken => taken.Operands[taken.Index]);

        return node is NewExpression { Initializer: { Count: > 0 } entries }
            && entries.ToList().FindLastIndex(StatementExits.Propagates) is >= 0 and var last
            ? exposed.Concat(entries.Take(last).Select(entry => entry.Value))
            : exposed;
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> Taken(FlowGraphs flowGraphs, object node)
    {
        return node switch
        {
            InvocationExpression invocation => OfCall(flowGraphs, invocation),
            NewExpression creation
                => Held(creation.Arguments, i => LocalLifetimes.Hands(flowGraphs, creation.Arguments, creation.Constructor?.ParametersList, i), InitializerExits.FollowArguments(creation))
                    .Concat(OfEntries(flowGraphs, creation)),
            ArrayLiteralExpression literal
                => Held(literal.Elements, i => BorrowedElements.SelectLease(literal.ElementType, literal.Elements[i]) is null),
            TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } deconstruction when tuple.Elements.Count == deconstruction.Targets.Count
                => Held(tuple.Elements, i => TakesElement(flowGraphs, deconstruction.Targets[i], tuple.Elements[i])),
            _ when IndexHandoffs.Repeated(flowGraphs, node) is { } repeated => IndexHandoffs.IsCopied(repeated.Index.Type) ? [] : [([repeated.Index], 0, true)],
            _ => Held(IndexHandoffs.OperandsOf(node), i => i == 0),
        };
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> OfCall(FlowGraphs flowGraphs, InvocationExpression call)
    {
        var operands = OwnedReceivers.OperandsOf(flowGraphs, call);
        var taken = operands.Count - call.Arguments.Count;
        return Held(operands, i => i < taken || LocalLifetimes.Hands(flowGraphs, call.Arguments, call.Parameters, i - taken));
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> OfEntries(FlowGraphs flowGraphs, NewExpression creation)
    {
        return creation.Initializer.Where(entry => LocalLifetimes.Stores(flowGraphs, entry))
            .Select(entry => ((IReadOnlyList<Expression>)[entry.Value], 0, InitializerExits.Follow(creation, entry)));
    }

    public static IEnumerable<Expression> At(FlowGraphs flowGraphs, IReadOnlyList<Expression> operands, int index, bool exitFollows = false, bool tuple = false)
    {
        if(!exitFollows && LocalLifetimes.Settled(flowGraphs, operands, index) == index)
        {
            return [];
        }

        return tuple && LocalLifetimes.IsRelevant(flowGraphs, operands[index].Type)
            ? ElementLeaves(flowGraphs, operands[index]).Where(leaf => IsFreshElement(flowGraphs, leaf))
            : HeldValue(flowGraphs, Operands.Unwrapped(CloneCalls.Taken(flowGraphs, operands[index])));
    }

    private static IEnumerable<Expression> HeldValue(FlowGraphs flowGraphs, Expression value, Expression? selection = null)
    {
        return value switch
        {
            ResultConstructionExpression or ResultIdentityExpression when LocalLifetimes.IsTracked(flowGraphs, value.Type) || LocalLifetimes.IsRelevant(flowGraphs, value.Type)
                => HeldValue(flowGraphs, LocalLifetimes.Peeled(flowGraphs, value), selection),
            SwitchExpression or CoalesceExpression => Operands.Selected(value).SelectMany(leaf => HeldValue(flowGraphs, leaf, value)),
            _ when selection is not null => HeldLeaf(flowGraphs, selection, value),
            var whole => (LocalLifetimes.IsTracked(flowGraphs, whole.Type) && whole is NewExpression or CloneExpression or ArrayLiteralExpression
                or InvocationExpression { Signature.Modifiers.IsRef: not true, Method: not { ReturnsWholeLoan: true } }) || IsFreshRelevant(flowGraphs, whole) ? [whole] : [],
        };
    }

    public static bool TakesElement(FlowGraphs flowGraphs, LocalVariable target, Expression element)
    {
        return LifetimeOwners.Owns(flowGraphs, target.Type, target.IsRef, target.Ownership)
            || (!target.IsRef && target.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
                && LocalLifetimes.IsRelevant(flowGraphs, target.Type) && ElementLeaves(flowGraphs, element).Any(leaf => IsFreshElement(flowGraphs, leaf)));
    }

    internal static IEnumerable<Expression> ElementLeaves(FlowGraphs flowGraphs, Expression element)
    {
        var value = LocalLifetimes.Peeled(flowGraphs, element);
        return value switch
        {
            SwitchExpression or CoalesceExpression => Operands.Selected(value).SelectMany(element => ElementLeaves(flowGraphs, element)),
            ResultPropagationExpression propagation when LocalLifetimes.Peeled(flowGraphs, propagation.Operand) is SwitchExpression or CoalesceExpression
                => ElementLeaves(flowGraphs, propagation.Operand),
            var leaf => [leaf],
        };
    }

    internal static bool IsFreshElement(FlowGraphs flowGraphs, Expression leaf)
    {
        return leaf is ResultPropagationExpression propagation
            ? IsFreshElement(flowGraphs, LocalLifetimes.Peeled(flowGraphs, propagation.Operand))
            : IsFreshRelevant(flowGraphs, leaf);
    }

    private static bool IsFreshRelevant(FlowGraphs flowGraphs, Expression operand)
    {
        return LocalLifetimes.EntersRelevant(flowGraphs, operand.Type) && (EndedValues.IsTemporary(operand) || operand is ArrayLiteralExpression or DefaultExpression);
    }

    private static IEnumerable<Expression> HeldLeaf(FlowGraphs flowGraphs, Expression selection, Expression leaf)
    {
        if(PatternBindings.Temporary(flowGraphs, leaf) || (leaf is ArrayLiteralExpression && LocalLifetimes.IsTracked(flowGraphs, leaf.Type)) || IsFreshRelevant(flowGraphs, leaf))
        {
            return [leaf];
        }

        return leaf is LocalReferenceExpression ? PatternBindings.YieldedOwners(flowGraphs, selection, leaf) : [];
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index, bool ExitFollows)> Held(
        IReadOnlyList<Expression> operands, Func<int, bool> taken, bool exitFollows = false)
    {
        return Enumerable.Range(0, operands.Count).Where(taken).Select(i => (operands, i, exitFollows));
    }
}
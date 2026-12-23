using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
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
        return Taken(node).SelectMany(taken => At(taken.Operands, taken.Index));
    }

    /// <summary>
    /// The operands still held when a later operand can leave the statement. This is narrower than
    /// <see cref="LocalLifetimes.Settled"/>, which also waits for operators and field reads: those never leave, so a
    /// pure method that writes only them after a propagated payload never drops it.
    /// </summary>
    public static IEnumerable<Expression> Exposed(object node)
    {
        return Taken(node).Where(taken => taken.Operands.Skip(taken.Index + 1).SelectMany(PurityJudge.ScopeNodes).Any(CanLeave))
            .Select(taken => taken.Operands[taken.Index]);
    }

    private static bool CanLeave(object node)
    {
        return node switch
        {
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } => false,
            ImplicitConversionExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or CastExpression { Operator.Modifiers.IsIntrinsic: true } => false,
            CoalesceExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => false,
            Expression expression => LocalLifetimes.MayThrow(expression),
            _ => false,
        };
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index)> Taken(object node)
    {
        return node switch
        {
            InvocationExpression invocation => OfCall(invocation),
            NewExpression creation
                => Held(creation.Arguments, i => LocalLifetimes.Hands(creation.Arguments, creation.Constructor?.ParametersList, i)),
            ArrayLiteralExpression literal
                => Held(literal.Elements, i => BorrowedElements.SelectLease(literal.ElementType, literal.Elements[i]) is null),
            TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } deconstruction when tuple.Elements.Count == deconstruction.Targets.Count
                => Held(tuple.Elements, i => deconstruction.Targets[i] is var target && LifetimeOwners.Owns(target.Type, target.IsRef, target.Ownership)),
            _ => [],
        };
    }

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index)> OfCall(InvocationExpression call)
    {
        var operands = OwnedReceivers.OperandsOf(call);
        var taken = operands.Count - call.Arguments.Count;
        return Held(operands, i => i < taken || LocalLifetimes.Hands(call.Arguments, call.Parameters, i - taken));
    }

    public static IEnumerable<Expression> At(IReadOnlyList<Expression> operands, int index)
    {
        if(LocalLifetimes.Settled(operands, index) == index)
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

    private static IEnumerable<(IReadOnlyList<Expression> Operands, int Index)> Held(IReadOnlyList<Expression> operands, Func<int, bool> taken)
    {
        return Enumerable.Range(0, operands.Count).Where(taken).Select(i => (operands, i));
    }
}
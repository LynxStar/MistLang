using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// A fresh linear operand stays its full expression's until the operation that takes it runs, so a later
/// operand that throws or propagates leaves while its end is still owed. Only an operand that is itself
/// the fresh value is held: a selection hands each leaf on where it is chosen, and holding one too would
/// end it twice.
/// </summary>
internal static class HeldOperands
{
    public static IEnumerable<Expression> Of(object node)
    {
        return node switch
        {
            InvocationExpression invocation
                => Held(invocation.Arguments, i => LocalLifetimes.Hands(invocation.Arguments, invocation.Parameters, i)),
            NewExpression creation
                => Held(creation.Arguments, i => LocalLifetimes.Hands(creation.Arguments, creation.Constructor?.ParametersList, i)),
            ArrayLiteralExpression literal
                => Held(literal.Elements, i => BorrowedElements.SelectLease(literal.ElementType, literal.Elements[i]) is null),
            TupleDeconstructionStatement { Initializer: TupleLiteralExpression tuple } deconstruction when tuple.Elements.Count == deconstruction.Targets.Count
                => Held(tuple.Elements, i => deconstruction.Targets[i] is var target && LifetimeOwners.Owns(target.Type, target.IsRef, target.Ownership)),
            _ => [],
        };
    }

    private static IEnumerable<Expression> Held(IReadOnlyList<Expression> operands, Func<int, bool> taken)
    {
        for(var i = 0; i < operands.Count; i++)
        {
            var operand = Operands.Unwrapped(operands[i]);
            if(operand is NewExpression or CloneExpression or InvocationExpression { Signature.Modifiers.IsRef: not true, Method: not { ReturnsWholeLoan: true } }
                && LocalLifetimes.IsTracked(operand.Type) && LocalLifetimes.Settled(operands, i) != i && taken(i))
            {
                yield return operand;
            }
        }
    }
}
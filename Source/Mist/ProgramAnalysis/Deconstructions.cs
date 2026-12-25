using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Expose deconstructions as individual writes so assignment rules also cover tuple targets.
/// Nonliteral values need synthetic element reads.
/// </summary>
internal static class Deconstructions
{
    public static IEnumerable<(Expression Target, Expression Value)> Pairs(AssignmentExpression assignment)
    {
        return Pairs(assignment.Target, assignment.Value);
    }

    /// <summary>
    /// The writes a rule about who may write judges: a spread into a pack writes the pack's own storage.
    /// </summary>
    public static IEnumerable<(Expression Target, Expression Value)> Stores(AssignmentExpression assignment)
    {
        return Pairs(assignment).Select(pair => (pair.Target is SpreadExpression { Operand: var pack } ? pack : pair.Target, pair.Value));
    }

    private static IEnumerable<(Expression Target, Expression Value)> Pairs(Expression target, Expression value)
    {
        if(target is not TupleLiteralExpression tuple)
        {
            yield return (target, value);
            yield break;
        }

        var literal = Unwrapped(value) as TupleLiteralExpression;

        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            var element = literal is not null && literal.Elements.Count == tuple.Elements.Count
                ? literal.Elements[i]
                : new MemberAccessExpression(value.Node, value, $"Item{i + 1}", ElementType(value.Type, i) ?? tuple.Elements[i].Type);

            foreach(var pair in Pairs(tuple.Elements[i], element))
            {
                yield return pair;
            }
        }
    }

    public static bool IsSplit(TupleLiteralExpression literal, IReadOnlyDictionary<object, object> parents)
    {
        var path = new List<int>();
        object node = literal;

        while(parents.TryGetValue(node, out var parent))
        {
            switch(parent)
            {
                case ImplicitConversionExpression { Operator: null }:
                    node = parent;
                    continue;
                case TupleLiteralExpression outer:
                    path.Insert(0, IndexOf(outer.Elements, node));
                    node = parent;
                    continue;
                case AssignmentExpression assignment when ReferenceEquals(assignment.Target, node):
                    return true;
                case AssignmentExpression assignment:
                    return ReferenceEquals(assignment.Value, node) && At(assignment.Target, path) is TupleLiteralExpression target
                        && target.Elements.Count == literal.Elements.Count;
                case TupleDeconstructionStatement deconstruction:
                    return path.Count == 0 && ReferenceEquals(deconstruction.Initializer, node) && deconstruction.Targets.Count == literal.Elements.Count;
                default:
                    return false;
            }
        }

        return false;
    }

    private static Expression? At(Expression target, List<int> path)
    {
        foreach(var index in path)
        {
            if(target is not TupleLiteralExpression tuple || index < 0 || index >= tuple.Elements.Count)
            {
                return null;
            }

            target = tuple.Elements[index];
        }

        return target;
    }

    private static int IndexOf(IReadOnlyList<Expression> elements, object node)
    {
        for(var i = 0; i < elements.Count; i++)
        {
            if(ReferenceEquals(elements[i], node))
            {
                return i;
            }
        }

        return -1;
    }

    private static IMistType? ElementType(IMistType type, int index)
    {
        return type switch
        {
            INamedTupleType named => ElementType(named.Underlying, index),
            ITupleType tuple when index < tuple.ElementTypes.Count => tuple.ElementTypes[index],
            _ => null,
        };
    }

    private static Expression Unwrapped(Expression expression)
    {
        return expression is ImplicitConversionExpression { Operator: null } conversion ? Unwrapped(conversion.Operand) : expression;
    }
}
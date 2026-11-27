using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Expose deconstructions as individual writes so assignment rules also cover tuple targets.
/// Nonliteral values need synthetic element reads. A deconstruction takes its tuple apart: a literal in a split
/// position is never a tuple value, and a non-literal split operand is consumed whole (ownership-v3 Requirement 10.5).
/// </summary>
internal static class Deconstructions
{
    public static IEnumerable<(Expression Target, Expression Value)> Pairs(AssignmentExpression assignment)
    {
        return Elements(assignment).Select(element => (element.Target, element.Value));
    }

    public static IEnumerable<(Expression Target, Expression Value, Expression? Operand)> Elements(AssignmentExpression assignment)
    {
        return Elements(assignment.Target, assignment.Value, operand: null);
    }

    public static IEnumerable<Expression> Splits(object node)
    {
        return node switch
        {
            AssignmentExpression { Target: TupleLiteralExpression } assignment => Elements(assignment)
                .Select(element => element.Operand).OfType<Expression>().Distinct(ReferenceEqualityComparer.Instance).Cast<Expression>(),
            TupleDeconstructionStatement { Initializer: var initializer } when Unwrapped(initializer) is not TupleLiteralExpression => [initializer],
            _ => [],
        };
    }

    public static IEnumerable<(Expression Operand, IReadOnlyList<(Expression Argument, Parameter Parameter)> Slots)> Spreads(
        IEnumerable<(Expression Argument, Parameter Parameter)> pairs)
    {
        return pairs
            .Where(pair => pair.Argument is MemberAccessExpression { Member: null, MemberName: var name } access
                && name.StartsWith("Item", StringComparison.Ordinal) && !ReferenceEquals(access.Node, access.Receiver.Node))
            .GroupBy(pair => ((MemberAccessExpression)pair.Argument).Receiver, ReferenceEqualityComparer.Instance)
            .Where(group => group.Count() > 1)
            .Select(group => ((Expression)group.Key!, (IReadOnlyList<(Expression, Parameter)>)group.ToList()));
    }

    public static bool Consumes(IReadOnlyList<(Expression Argument, Parameter Parameter)> slots, Func<Parameter, bool> foreign)
    {
        return slots.Any(slot => slot.Parameter.Modifier is { Ownership: OwnershipKind.Owned, IsRef: false } || foreign(slot.Parameter));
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

    private static IEnumerable<(Expression Target, Expression Value, Expression? Operand)> Elements(Expression target, Expression value, Expression? operand)
    {
        if(target is not TupleLiteralExpression tuple)
        {
            yield return (target, value, operand);
            yield break;
        }

        var literal = Unwrapped(value) as TupleLiteralExpression;
        var split = literal is not null && literal.Elements.Count == tuple.Elements.Count;
        var consumed = operand ?? (split ? null : value);

        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            var element = split
                ? literal!.Elements[i]
                : new MemberAccessExpression(value.Node, value, $"Item{i + 1}", ElementType(value.Type, i) ?? tuple.Elements[i].Type);

            foreach(var pair in Elements(tuple.Elements[i], element, consumed))
            {
                yield return pair;
            }
        }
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
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// The members a construct calls on a value without writing the call: what a pattern reads of its scrutinee, what a loop
/// begins with, and what a from-end index or a slice counts. A member of a nested value is called on that value alone.
/// </summary>
internal static class ImplicitReceiverCalls
{
    public static IEnumerable<(Expression Receiver, object Member)> Of(object node)
    {
        return node switch
        {
            IsPatternExpression test => Matched(test.Pattern, test.Scrutinee),
            SwitchExpression choice => choice.Arms.SelectMany(arm => Matched(arm.Pattern, choice.Scrutinee)),
            ForEachStatement { GetEnumerator: { } begins } loop => [(loop.Collection, begins)],
            _ => CountedIndex(node) is { } index ? Counted(index) : [],
        };
    }

    public static IndexExpression? CountedIndex(object node)
    {
        var place = node switch
        {
            AssignmentExpression assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            _ => node,
        };

        return place is IndexExpression { FromEnd: not null } or IndexExpression { Slice: not null } ? (IndexExpression)place : null;
    }

    private static IEnumerable<(Expression Receiver, object Member)> Counted(IndexExpression index)
    {
        return new object?[] { index.FromEnd?.Count, index.Slice?.Count, index.Slice?.Indexer, index.Slice?.Method }
            .OfType<object>().Select(member => (index.Receiver, member));
    }

    private static IEnumerable<(Expression Receiver, object Member)> Matched(Pattern pattern, Expression scrutinee)
    {
        return pattern switch
        {
            PropertyPattern properties => properties.Subpatterns.Select(PatternCalls.GetterOf).OfType<object>().Select(member => (scrutinee, member)),
            ListPattern list => PatternCalls.Of(list).Select(member => (scrutinee, member)),
            TypeTestPattern { Refinement: { } refinement } => Matched(refinement, scrutinee),
            NegatedPattern negated => Matched(negated.Operand, scrutinee),
            ConjunctionPattern conjunction => conjunction.Operands.SelectMany(operand => Matched(operand, scrutinee)),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(operand => Matched(operand, scrutinee)),
            TuplePattern tuple when Operands.Unwrapped(scrutinee) is TupleLiteralExpression literal && literal.Elements.Count == tuple.Elements.Count =>
                tuple.Elements.Zip(literal.Elements).SelectMany(part => Matched(part.First, part.Second)),
            _ => [],
        };
    }
}
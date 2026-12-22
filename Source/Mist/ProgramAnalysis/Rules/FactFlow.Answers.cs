using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    // A logical operator or a pattern test gives its answer on two paths, and a later test of that answer rules a path
    // out only when both paths state it of one value. So the value is made before the paths part, at the step that
    // opens the leftmost operand, and only for an answer a pattern goes on to test.
    private readonly Dictionary<object, List<Expression>> answers = Answers(graph);

    private static Dictionary<object, List<Expression>> Answers(FlowGraph? graph)
    {
        var answers = new Dictionary<object, List<Expression>>(ReferenceEqualityComparer.Instance);
        var tested = new Stack<Expression>((graph?.Blocks.SelectMany(block => block.Steps) ?? [])
            .Select(step => step.SelectionTarget?.Scrutinee ?? (step.Node as IsPatternExpression)?.Scrutinee).OfType<Expression>().Distinct());
        while(tested.TryPop(out var read))
        {
            if(read is TupleLiteralExpression tuple)
            {
                tuple.Elements.ToList().ForEach(tested.Push);
            }
            else if(IsAnswer(read))
            {
                var first = read;
                while(first is BinaryExpression or UnaryExpression && IsAnswer(first))
                {
                    first = first is BinaryExpression both ? both.Left : ((UnaryExpression)first).Operand;
                }

                if(!answers.TryGetValue(first, out var opened))
                {
                    opened = [];
                    answers.Add(first, opened);
                }

                opened.Add(read);
            }
        }

        return answers;
    }

    private static bool IsAnswer(object node)
    {
        return node is BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr }
            or UnaryExpression { OperatorKind: UnaryOperatorKind.LogicalNot } or IsPatternExpression;
    }

    private FactState Asked(FactState state, FlowStep first)
    {
        var opens = first.Kind == (first.Node is IsPatternExpression ? FlowStepKind.Run : FlowStepKind.Evaluate);
        foreach(var answer in (opens ? answers.GetValueOrDefault(first.Node) : null) ?? [])
        {
            state = state with { Bindings = state.Bindings.Set(answer, new Value(answer.Type, RefinementFindings.Display(answer), answer.Node)) };
        }

        return state;
    }

    private static Term? Answer(ref FactState state, FlowStep step)
    {
        if(!IsAnswer(step.Node) || state.Bindings.Get(step.Node) is not { } value)
        {
            return null;
        }

        state = state with
        {
            Bindings = state.Bindings.Remove([step.Node]),
            Bag = state.Bag.Add(new Fact(new Term(value).Subtract(new Term(step.Holds ? 1 : 0)), Relation.Equal)),
        };
        return new Term(value);
    }
}
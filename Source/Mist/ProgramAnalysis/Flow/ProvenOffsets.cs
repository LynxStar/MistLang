using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The range bounds and offsets from the end that cannot be negative where a body evaluates them. The value facts are
/// solved only for an offset whose constant or type does not answer, since most bodies never ask.
/// </summary>
internal sealed class ProvenOffsets(object root)
{
    private HashSet<Expression>? proven;

    public bool Contains(FlowGraphs flowGraphs, Expression offset)
    {
        return RangeBound.Of(offset) is { Values.Low: >= 0 } || (proven ??= Solve(flowGraphs)).Contains(offset);
    }

    private HashSet<Expression> Solve(FlowGraphs flowGraphs)
    {
        var found = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        var graph = flowGraphs.GraphOf(root);
        var lifted = new LiftedReturns(flowGraphs);
        var reading = new FactReading(lifted, flowGraphs.FactValues);

        new FactFlow(flowGraphs, BodyHolders.Of(root, flowGraphs), lifted, graph: graph).Solve(graph, FactFlow.Nothing, []).Replay((state, step) =>
        {
            foreach(var offset in step.Kind == FlowStepKind.Evaluate ? OffsetsOf(step.Node) : [])
            {
                var term = reading.Evaluated(ref state, offset);
                if(Chain.Prove(state.Bag, new Fact(term.Scale(-1)).Denial(), term.Variables.ToHashSet()) is Proven)
                {
                    _ = found.Add(offset);
                }
            }
        });

        return found;
    }

    private static IEnumerable<Expression> OffsetsOf(object node)
    {
        return node switch
        {
            RangeExpression range => new[] { range.Start, range.End }.OfType<Expression>().Where(bound => !RangeBound.IsIndex(bound.Type)),
            UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd } fromEnd => [fromEnd.Operand],
            _ => [],
        };
    }
}
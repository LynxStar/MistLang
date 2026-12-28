using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal static class SlotIndices
{
    public static Func<LocalReferenceExpression, Int128?> Resolve(FlowGraphs flowGraphs,
        List<(object Root, FlowGraph Graph)> flows, List<FlowStep> steps)
    {
        Dictionary<LocalReferenceExpression, Int128?>? reads = null;
        foreach(var step in steps)
        {
            switch(step.Node)
            {
                case ReplaceExpression { DisplacesLoan: true } replace:
                    include(SourceWrite.Of(replace).Target);
                    break;
                case SwapExpression swap when SourceWrite.Sides(swap) is (var left, var right) && BorrowedElements.DisplacedLoan(left) is not null:
                    include(left);
                    include(right);
                    break;
            }
        }

        if(reads is null)
        {
            return _ => null;
        }

        foreach(var (root, graph) in flows)
        {
            var flow = new FactFlow(flowGraphs, BodyHolders.Of(root, flowGraphs), new LiftedReturns(flowGraphs), graph: graph);
            flow.Solve(graph, FactFlow.Nothing, []).Replay((state, step) =>
            {
                if(step is { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read } && reads.ContainsKey(read)
                    && state.TryGetValue(read.Local, out var known) && known.Values.Low is { } low && known.Values.High == low)
                {
                    reads[read] = low;
                }
            });
        }

        return read => reads.GetValueOrDefault(read);

        void include(Expression slot)
        {
            if(slot is IndexExpression index && UsesTable.IndexOperand(index.Index) is LocalReferenceExpression read)
            {
                reads ??= new(ReferenceEqualityComparer.Instance);
                reads[read] = null;
            }
        }
    }
}
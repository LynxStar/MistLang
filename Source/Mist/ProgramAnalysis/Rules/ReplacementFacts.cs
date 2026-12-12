using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ReplacementFacts(FlowGraph graph, FactFlow flow, FlowSolution<FactState> solution)
{
    private readonly Dictionary<Expression, (FlowBlock Block, int Index)> evaluations = Evaluations(graph);

    public FactState? AtWrite(Expression value, ReplaceExpression replace)
    {
        if(!evaluations.TryGetValue(value, out var start) || !solution.Reaches(start.Block) || !evaluations.TryGetValue(replace, out var write))
        {
            return null;
        }

        var state = solution.At(start.Block);
        for(var i = 0; i <= start.Index; i++)
        {
            state = flow.Transfer(state, start.Block.Steps[i]);
        }

        if(ReferenceEquals(start.Block, write.Block))
        {
            for(var i = start.Index + 1; i < write.Index; i++)
            {
                state = flow.Transfer(state, start.Block.Steps[i]);
            }

            return state.Bag.Unreachable ? null : state;
        }

        // Replay the evaluation suffix from this value alone, so other arms cannot erase its facts and later effects still run in order.
        var blocks = new Dictionary<FlowBlock, FlowBlock>();
        var pending = new Queue<FlowBlock>();
        var entry = copy(start.Block, start.Index + 1);
        var destination = copy(write.Block, 0);
        while(pending.TryDequeue(out var original))
        {
            foreach(var successor in original.Successors)
            {
                blocks[original].Successors.Add(copy(successor, 0));
            }
        }

        var exit = new FlowBlock(blocks.Count);
        destination.Successors.Add(exit);
        var segment = new FlowGraph(entry, exit, [.. blocks.Values.OrderBy(block => block.Ordinal), exit], [], graph.Nested);
        var continued = FlowSolution<FactState>.Solve(segment, flow, state);
        return continued.ReachesExit && !continued.AtExit.Bag.Unreachable ? continued.AtExit : null;

        FlowBlock copy(FlowBlock original, int first)
        {
            if(blocks.TryGetValue(original, out var copied))
            {
                return copied;
            }

            copied = new FlowBlock(blocks.Count);
            blocks.Add(original, copied);
            if(ReferenceEquals(original, write.Block))
            {
                copied.Steps.AddRange(original.Steps.Take(write.Index));
            }
            else
            {
                copied.Steps.AddRange(original.Steps.Skip(first));
                pending.Enqueue(original);
            }

            return copied;
        }
    }

    private static Dictionary<Expression, (FlowBlock Block, int Index)> Evaluations(FlowGraph graph)
    {
        var evaluations = new Dictionary<Expression, (FlowBlock, int)>(ReferenceEqualityComparer.Instance);
        foreach(var block in graph.Blocks)
        {
            for(var i = 0; i < block.Steps.Count; i++)
            {
                if(block.Steps[i] is { Kind: FlowStepKind.Evaluate, Node: Expression value })
                {
                    evaluations[value] = (block, i);
                }
            }
        }

        return evaluations;
    }
}
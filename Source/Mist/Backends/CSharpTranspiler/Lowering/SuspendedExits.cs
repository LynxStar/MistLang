using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// C# rewrites a <c>finally</c> that awaits so that the exit it interrupted is chosen by a test after it, and judges what must
/// survive the await as if the test could choose nothing and control ran on past the block. A break or return that leaves a
/// block with a task still to await therefore reaches, for C#, what follows the block as well as its own target.
/// </summary>
internal static class SuspendedExits
{
    public static FlowGraph RunningOn(FlowGraph graph, FlowSolution<StackSuspensionFlow.State> solution, StackSuspensionFlow flow)
    {
        var exits = graph.Blocks.Where(solution.Reaches)
            .Select(block => (Block: block, At: Completing(block, solution.At(block), flow))).Where(exit => exit.At.Count > 0).ToList();
        if(exits.Count == 0)
        {
            return graph;
        }

        var ends = new Dictionary<object, (FlowBlock Block, int At)>(ReferenceEqualityComparer.Instance);
        foreach(var block in graph.Blocks)
        {
            foreach(var at in Enumerable.Range(0, FirstExitStep(block)).Where(at => block.Steps[at].Kind == FlowStepKind.Leave))
            {
                ends[block.Steps[at].Node] = (block, at);
            }
        }

        var resumed = exits.SelectMany(exit => exit.At.Select(at => (From: (exit.Block, At: at), Leave: exit.Block.Steps[at].Node)))
            .Where(exit => ends.ContainsKey(exit.Leave)).Select(exit => (exit.From, To: ends[exit.Leave])).ToList();
        var cuts = resumed.SelectMany(edge => new[] { edge.From, edge.To }).ToLookup(cut => cut.Block, cut => cut.At);
        var blocks = graph.Blocks.Select(block => new FlowBlock(block.Ordinal)).ToList();
        var before = new Dictionary<(FlowBlock Block, int At), FlowBlock>();
        var after = new Dictionary<(FlowBlock Block, int At), FlowBlock>();
        foreach(var block in graph.Blocks)
        {
            var piece = blocks[block.Ordinal];
            var from = 0;
            foreach(var at in cuts[block].Distinct().Order())
            {
                piece.Steps.AddRange(block.Steps[from..(at + 1)]);
                before[(block, at)] = piece;
                var next = new FlowBlock(blocks.Count);
                blocks.Add(next);
                piece.Successors.Add(next);
                after[(block, at)] = piece = next;
                from = at + 1;
            }

            piece.Steps.AddRange(block.Steps[from..]);
            piece.Successors.AddRange(block.Successors.Select(successor => blocks[successor.Ordinal]));
        }

        foreach(var (from, to) in resumed)
        {
            before[from].Successors.Add(after[to]);
        }

        return new FlowGraph(blocks[graph.Entry.Ordinal], blocks[graph.Exit.Ordinal], blocks,
            [.. graph.Loops.Select(loop => new FlowLoop(blocks[loop.Header.Ordinal], blocks[loop.Latch.Ordinal], loop.Body))], graph.Nested);
    }

    private static List<int> Completing(FlowBlock block, StackSuspensionFlow.State state, StackSuspensionFlow flow)
    {
        var exit = FirstExitStep(block);
        var completing = new List<int>();
        for(var at = 0; at < block.Steps.Count; at++)
        {
            if(at > exit && flow.Completing(state, block.Steps[at]).Any())
            {
                completing.Add(at);
            }

            state = flow.Transfer(state, block.Steps[at]);
        }

        return completing;
    }

    private static int FirstExitStep(FlowBlock block)
    {
        var exit = block.Steps.FindIndex(step => step is { Kind: FlowStepKind.Evaluate, Node: ReturnStatement or BreakStatement });
        return exit < 0 ? block.Steps.Count : exit;
    }
}
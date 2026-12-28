using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private sealed class LoopChanges(IReadOnlyList<StepChanges> changes)
    {
        public static Dictionary<FlowBlock, LoopChanges> Of(FlowGraph? graph, Func<FlowStep, StepChanges> describe)
        {
            var result = new Dictionary<FlowBlock, LoopChanges>();
            if(graph is null || graph.Loops.Count == 0)
            {
                return result;
            }

            var predecessors = graph.Blocks.Select(_ => new List<FlowBlock>()).ToArray();
            foreach(var block in graph.Blocks)
            {
                foreach(var successor in block.Successors)
                {
                    predecessors[successor.Ordinal].Add(block);
                }
            }

            foreach(var loop in graph.Loops)
            {
                // Only paths back to the header can change the next round; nested function bodies belong to separate graphs.
                var region = new HashSet<FlowBlock> { loop.Header };
                var pending = new Stack<FlowBlock>();
                pending.Push(loop.Latch);
                while(pending.TryPop(out var block))
                {
                    if(!region.Add(block))
                    {
                        continue;
                    }

                    foreach(var predecessor in predecessors[block.Ordinal])
                    {
                        pending.Push(predecessor);
                    }
                }

                var changes = graph.Blocks.Where(region.Contains).SelectMany(block => block.Steps).Select(describe);
                result.Add(loop.Header, new LoopChanges([.. changes.Where(change => change.HasWrites)]));
            }

            return result;
        }

        public bool Writes(object holder, FactState incoming, FactFlow flow)
        {
            if(IsObjectState(holder))
            {
                return true;
            }

            if(holder is Presence presence)
            {
                holder = presence.Local;
            }

            return changes.Any(change => change.Affects(holder, incoming, flow));
        }
    }
}
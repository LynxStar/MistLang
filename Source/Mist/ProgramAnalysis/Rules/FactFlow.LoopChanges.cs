using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private sealed class LoopChanges(IReadOnlyList<object> nodes)
    {
        public static Dictionary<FlowBlock, LoopChanges> Of(FlowGraph? graph)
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

                var nodes = graph.Blocks.Where(region.Contains).SelectMany(block => block.Steps)
                    .Where(step => step is { Kind: FlowStepKind.Run, Node: NewExpression }
                        or { Kind: FlowStepKind.Evaluate, Node: ObjectInitializerAssignment { IsTargetFailed: false } }
                        or { Kind: FlowStepKind.Evaluate, Node: Expression and not NewExpression { Initializer.Count: > 0 } })
                    .Select(step => step.Node).ToList();
                result.Add(loop.Header, new LoopChanges(nodes));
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

            foreach(var node in nodes)
            {
                var target = node switch
                {
                    AssignmentExpression assignment => assignment.Target,
                    CompoundAssignmentExpression compound => compound.Target,
                    _ => null,
                };
                if(target is not null && (Ends(flow, ref incoming, target, holder) || flow.holders.Reach(target).Covers(holder)))
                {
                    return true;
                }

                foreach(var exchanged in Exchanges.Written(node))
                {
                    if(Ends(flow, ref incoming, exchanged, holder) || flow.holders.Reach(exchanged).Covers(holder))
                    {
                        return true;
                    }
                }

                var byRef = holder is LocalVariable { Parameter.Modifier.IsRef: true };
                var mayWrite = byRef ? flow.effects.MayWriteUnhanded(node) : holder is Field { Modifiers.IsReadonly: false } && flow.effects.MayWrite(node);
                if(((holder is Field || byRef) && target is ThisExpression) || mayWrite
                    || (node is Expression expression && flow.holders.Called(expression).Covers(holder)))
                {
                    return true;
                }

                foreach(var location in WrittenArguments(node))
                {
                    if(Ends(flow, ref incoming, location, holder) || flow.holders.Reach(location).Covers(holder))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool Ends(FactFlow flow, ref FactState incoming, Expression place, object holder)
        {
            if(BodyHolders.ReturnsRef(place))
            {
                foreach(var named in BodyHolders.Places(place))
                {
                    if(Ends(flow, ref incoming, named, holder))
                    {
                        return true;
                    }
                }

                return false;
            }

            return flow.reading.Holder(ref incoming, place) is { } written
                && (Equals(written, holder) || flow.holders.AliasesOf(written).Contains(holder));
        }
    }
}
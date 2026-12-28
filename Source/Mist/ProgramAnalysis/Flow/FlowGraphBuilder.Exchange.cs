using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

// An exchange reads and writes its locations in its own step, so only the parts that name each location are
// evaluated before it. A replace evaluates its value before it names its slot (ownership-v3 Requirement 8.5).
internal sealed partial class FlowGraphBuilder
{
    private FlowBlock Swap(SwapExpression swap, FlowBlock current)
    {
        foreach(var write in SourceWrite.Exchanges(swap))
        {
            current = TargetParts(write.Target, current);
        }

        current.Steps.Add(Evaluate(swap));
        return current;
    }

    private FlowBlock Replace(ReplaceExpression replace, FlowBlock current)
    {
        var write = SourceWrite.Of(replace);
        current = TargetParts(write.Target, Expression(write.Value, current));
        current.Steps.Add(Evaluate(replace));
        return current;
    }
}
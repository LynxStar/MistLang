using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

// An exchange reads and writes its locations in one step, so only the parts that name each location are
// evaluated before it, as for an assignment's target, and the locations themselves are left to the exchange's
// own step. A replace evaluates its value before it names its slot (ownership-v3 Requirement 8.5).
internal sealed partial class FlowGraphBuilder
{
    private FlowBlock Swap(SwapExpression swap, FlowBlock current)
    {
        current = TargetParts(swap.Right, TargetParts(swap.Left, current));
        current.Steps.Add(Evaluate(swap));
        return current;
    }

    private FlowBlock Replace(ReplaceExpression replace, FlowBlock current)
    {
        current = TargetParts(replace.Slot, Expression(replace.Value, current));
        current.Steps.Add(Evaluate(replace));
        return current;
    }
}
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal static class HeldOperands
{
    public static IEnumerable<Expression> Of(FlowGraphs flowGraphs, object node)
    {
        return flowGraphs.HandoffsOf(node).Transfers().SelectMany(handoff => handoff.Held(flowGraphs));
    }

    public static IEnumerable<Expression> Exposed(FlowGraphs flowGraphs, object node, ProvenOffsets offsets)
    {
        return flowGraphs.HandoffsOf(node).Transfers(offsets)
            .Where(handoff => handoff.Pending)
            .Select(handoff => handoff.Value);
    }

    internal static bool IsFreshElement(FlowGraphs flowGraphs, Expression leaf)
    {
        return leaf is ResultPropagationExpression propagation
            ? IsFreshElement(flowGraphs, HandoffValues.Payload(flowGraphs, propagation.Operand))
            : HandoffValues.FreshRelevant(flowGraphs, leaf);
    }
}
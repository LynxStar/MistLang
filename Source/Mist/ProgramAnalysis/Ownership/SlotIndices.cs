using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Ownership;

internal sealed class SlotIndices(Func<LocalReferenceExpression, Int128?> numberAt)
{
    public static SlotIndices Unknown { get; } = new(_ => null);

    public SlotProof Element(Place array, IndexExpression index, SlotProofKind kind)
    {
        return index is { FromEnd: null, Slice: null }
            ? Resolve(array, index.Index, kind)
            : new SlotProof(array, null, null, kind);
    }

    public SlotProof Resolve(Place array, Expression index, SlotProofKind kind)
    {
        while(index is ImplicitConversionExpression { Operator: null } conversion
            && ReferenceEquals(Requirement.Unrefined(conversion.Operand.Type), Requirement.Unrefined(conversion.Type)))
        {
            index = conversion.Operand;
        }

        // A guard follows the name between barriers. Only lender provenance follows a number across different names.
        if(index is LocalReferenceExpression { Local.IsRef: false } read)
        {
            return new SlotProof(array, read.Local, kind == SlotProofKind.Lender ? numberAt(read) : null, kind);
        }

        var number = kind == SlotProofKind.Lender ? Requirement.Constant(index)
            : index is LiteralExpression literal ? IntegralConstant.Of(literal.Value) : null;
        return new SlotProof(array, null, number, kind);
    }

    public static SlotIndices For(FlowGraphs flowGraphs,
        List<(object Root, FlowGraph Graph)> flows)
    {
        var numbers = new Lazy<Dictionary<LocalReferenceExpression, Int128?>>(() => Numbers(flowGraphs, flows));
        return new SlotIndices(read => numbers.Value.GetValueOrDefault(read));
    }

    private static Dictionary<LocalReferenceExpression, Int128?> Numbers(FlowGraphs flowGraphs, List<(object Root, FlowGraph Graph)> flows)
    {
        var reads = new Dictionary<LocalReferenceExpression, Int128?>(ReferenceEqualityComparer.Instance);
        foreach(var (root, graph) in flows)
        {
            var flow = new FactFlow(flowGraphs, BodyHolders.Of(root, flowGraphs), new LiftedReturns(flowGraphs), graph: graph);
            flow.Solve(graph, FactFlow.Nothing, []).Replay((state, step) =>
            {
                if(step is { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read }
                    && state.TryGetValue(read.Local, out var known) && known.Values.Low is { } low && known.Values.High == low)
                {
                    reads[read] = low;
                }
            });
        }

        return reads;
    }
}
using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// One model node kind in the uses table: what the node stands for as an operand, and the calls each of its
/// steps makes. A kind with no row throws, so a body that reaches one fails loudly and is never passed.
/// </summary>
internal sealed record Row(Type Kind, Func<object, BodyView, Stands> Operand, Func<FlowStep, BodyView, ImmutableArray<Call>> Uses)
{
    public Func<FlowStep, BodyView, bool>? PreservesGuards { get; init; }

    public Row PreservingGuardsOnEvaluation()
    {
        return this with { PreservesGuards = (step, _) => step.Kind == FlowStepKind.Evaluate };
    }

    public static Row For<TNode>(Func<TNode, BodyView, Stands> operand, Func<TNode, FlowStep, BodyView, ImmutableArray<Call>> uses,
        Func<TNode, FlowStepKind, BodyView, bool>? preservesGuards = null)
        where TNode : class
    {
        return new Row(typeof(TNode), (node, view) => operand((TNode)node, view), (step, view) => uses((TNode)step.Node, step, view))
        {
            PreservesGuards = preservesGuards is null ? null : (step, view) => preservesGuards((TNode)step.Node, step.Kind, view),
        };
    }

    public static Row Inert<TNode>(Stands stands)
        where TNode : class
    {
        return new Row(typeof(TNode), (_, _) => stands, (_, _) => []);
    }

    internal static NotSupportedException Missing(Type kind)
    {
        return new NotSupportedException($"The uses table has no row written for {kind.Name}.");
    }
}
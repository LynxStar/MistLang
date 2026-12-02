using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// One model node kind in the uses table: what the node stands for as an operand, and the calls each of its
/// steps makes. A row not yet written throws, so a body that reaches one fails loudly and is never passed.
/// </summary>
internal sealed record Row(Type Kind, Func<object, BodyView, Stands> Operand, Func<FlowStep, BodyView, ImmutableArray<Call>> Uses, bool IsWritten = true)
{
    public static Row For<TNode>(Func<TNode, BodyView, Stands> operand, Func<TNode, FlowStep, BodyView, ImmutableArray<Call>> uses)
        where TNode : class
    {
        return new Row(typeof(TNode), (node, view) => operand((TNode)node, view), (step, view) => uses((TNode)step.Node, step, view));
    }

    public static Row Inert<TNode>(Stands stands)
        where TNode : class
    {
        return new Row(typeof(TNode), (_, _) => stands, (_, _) => []);
    }

    public static Row Unwritten<TNode>()
        where TNode : class
    {
        return new Row(typeof(TNode), (_, _) => throw Missing(typeof(TNode)), (_, _) => throw Missing(typeof(TNode)), IsWritten: false);
    }

    internal static NotSupportedException Missing(Type kind)
    {
        return new NotSupportedException($"The uses table has no row written for {kind.Name}.");
    }
}
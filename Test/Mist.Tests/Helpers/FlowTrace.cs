using Mist.ProgramAnalysis.Flow;

namespace Mist.Tests.Helpers;

internal static class FlowTrace
{
    public static List<FlowStep> Along(FlowGraph graph, params int[] turns)
    {
        var steps = new List<FlowStep>();
        var taken = 0;

        for(var block = graph.Entry; block != graph.Exit;)
        {
            steps.AddRange(block.Steps);
            block = block.Successors.Count == 1 ? block.Successors[0] : block.Successors[turns[taken++]];
        }

        Assert.Equal(turns.Length, taken);
        return steps;
    }

    // Run, End and Leave steps always show, so one in an unexpected place fails; any other step shows only where the expected list names it.
    public static void Shows(IEnumerable<FlowStep> steps, params (FlowStepKind Kind, object Node)[] expected)
    {
        var shown = steps.Select(step => (step.Kind, step.Node)).Where(step =>
            step.Kind is FlowStepKind.Run or FlowStepKind.End or FlowStepKind.Leave || expected.Contains(step, SameStep.Instance));

        Assert.Equal(expected, shown, SameStep.Instance);
    }

    private sealed class SameStep : IEqualityComparer<(FlowStepKind Kind, object Node)>
    {
        public static readonly SameStep Instance = new();

        public bool Equals((FlowStepKind Kind, object Node) left, (FlowStepKind Kind, object Node) right)
        {
            return left.Kind == right.Kind && ReferenceEquals(left.Node, right.Node);
        }

        public int GetHashCode((FlowStepKind Kind, object Node) step)
        {
            return (int)step.Kind;
        }
    }
}
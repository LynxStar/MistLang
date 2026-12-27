using Mist.ProgramAnalysis.Flow;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class EmissionFlow
{
    private static readonly FlowGraphs Detached = new(weakRoots: true);

    [ThreadStatic]
    private static FlowGraphs? entered;

    public static FlowGraphs Graphs => entered ?? Detached;

    public static IDisposable Enter(FlowGraphs graphs)
    {
        var scope = new Scope(entered);
        entered = graphs;
        return scope;
    }

    private sealed class Scope(FlowGraphs? outer) : IDisposable
    {
        public void Dispose()
        {
            entered = outer;
        }
    }
}
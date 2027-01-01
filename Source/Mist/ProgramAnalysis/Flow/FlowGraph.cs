using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// Each reached node has one Evaluate step per path, in evaluation order. Lambda and async bodies
/// have separate graphs in <see cref="Nested"/>, keyed by their creating expressions: their execution
/// is unknown to the enclosing body, so their assignments do not count outside and their reads use
/// the state at creation.
/// </summary>
internal sealed class FlowGraph(
    FlowBlock entry,
    FlowBlock exit,
    IReadOnlyList<FlowBlock> blocks,
    IReadOnlyList<FlowLoop> loops,
    IReadOnlyDictionary<object, FlowGraph> nested,
    IReadOnlyDictionary<SyntaxNode, FlowSite>? syntaxSites = null,
    IReadOnlyDictionary<LocalFunctionStatement, FlowSite>? localFunctionSites = null)
{
    public FlowBlock Entry { get; } = entry;

    public FlowBlock Exit { get; } = exit;

    public IReadOnlyList<FlowBlock> Blocks { get; } = blocks;

    public IReadOnlyList<FlowLoop> Loops { get; } = loops;

    public IReadOnlyDictionary<object, FlowGraph> Nested { get; } = nested;

    public IReadOnlyList<(FlowSite From, FlowBlock To)> CheckingEntries { get; init; } = [];

    public IReadOnlySet<SwitchArm> FallibleGuards { get; init; } = new HashSet<SwitchArm>(ReferenceEqualityComparer.Instance);

    public bool GuardCanFail(SwitchArm arm)
    {
        return FallibleGuards.Contains(arm) || Nested.Values.Any(graph => graph.GuardCanFail(arm));
    }

    public IReadOnlyDictionary<SyntaxNode, FlowSite> SyntaxSites { get; } = syntaxSites
        ?? new Dictionary<SyntaxNode, FlowSite>();

    public IReadOnlyDictionary<LocalFunctionStatement, FlowSite> LocalFunctionSites { get; } = localFunctionSites
        ?? new Dictionary<LocalFunctionStatement, FlowSite>();

    public IEnumerable<FlowBlock> ReachableBlocks()
    {
        var seen = new bool[Blocks.Count];
        var pending = new Stack<FlowBlock>();
        pending.Push(Entry);
        seen[Entry.Ordinal] = true;
        while(pending.TryPop(out var block))
        {
            yield return block;
            foreach(var successor in block.Successors)
            {
                if(!seen[successor.Ordinal])
                {
                    pending.Push(successor);
                    seen[successor.Ordinal] = true;
                }
            }
        }
    }
}

internal sealed class FlowSite(FlowBlock block, int beforeStep)
{
    public FlowBlock Block { get; } = block;

    public int BeforeStep { get; } = beforeStep;
}

internal sealed record FlowLoop(FlowBlock Header, FlowBlock Latch, Block Body);

internal sealed class FlowBlock(int ordinal)
{
    public int Ordinal { get; } = ordinal;

    public List<FlowStep> Steps { get; } = [];

    public List<FlowBlock> Successors { get; } = [];
}
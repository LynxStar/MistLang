using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What each read finds. While a body or one run of a function is solved, a read answers for that run alone, so what one run
/// of a function stores or returns is not mixed with another. The body is judged by the reads of all runs in the last round.
/// A function with no run the pass follows is judged by what holds at every point after it is handed on, or created where it
/// is not: it may run at any of them or at none, and refusing on what only some of them hold would refuse a valid program.
/// </summary>
internal sealed partial class HeldValues
{
    private const int StartsFollowed = 8;

    private readonly Reads known = new(null);
    private readonly HashSet<object> followedRuns = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> runWhereHanded = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<Holdings>> starts = new(ReferenceEqualityComparer.Instance);
    private Reads judged = new(null);
    private Reads? frame;
    private bool isUnfollowed;

    private ImmutableHashSet<Held>? ReadAt(Expression read)
    {
        return frame?.At(read) ?? (IsOrdered ? judged.At(read) : null) ?? (IsOrdered && frame is null ? null : known.At(read));
    }

    private void Read(Expression read, ImmutableHashSet<Held> held)
    {
        frame?.Set(read, held);

        if(!isRunningOthers)
        {
            grew |= known.Add(read, held);
            _ = IsOrdered && judged.Add(read, held);
        }
    }

    private void SolveNested(FlowGraph graph, FlowSolution<Holdings> solution)
    {
        if(graph.Nested.Count == 0 || isRunningOthers)
        {
            return;
        }

        var within = new Dictionary<FlowBlock, Holdings>(ReferenceEqualityComparer.Instance);
        var created = new Dictionary<object, List<(FlowBlock Block, Holdings After)>>(ReferenceEqualityComparer.Instance);
        var handed = new Dictionary<object, List<(FlowBlock Block, Holdings After)>>(ReferenceEqualityComparer.Instance);

        foreach(var block in graph.Blocks.Where(solution.Reaches))
        {
            var state = solution.At(block);
            var states = new List<Holdings> { state };

            foreach(var step in block.Steps)
            {
                state = Transfer(state, step);
                states.Add(state);
            }

            var after = state;

            for(var i = block.Steps.Count - 1; i >= 0; i--)
            {
                after = Throughout(after, states[i + 1]);

                if(block.Steps[i] is not { Kind: FlowStepKind.Evaluate, Node: Expression node })
                {
                    continue;
                }

                if(graph.Nested.ContainsKey(node))
                {
                    created[node] = [(block, after)];
                }

                foreach(var function in HandedAt(node, states[i]))
                {
                    handed[function] = [.. handed.GetValueOrDefault(function, []), (block, after)];
                }
            }

            within[block] = Throughout(after, states[0]);
        }

        var anywhere = within.Values.Aggregate(Throughout);

        foreach(var (creation, nested) in graph.Nested)
        {
            var function = creation is LocalFunctionStatement local ? local.Function : creation;

            if(!IsOrdered)
            {
                Solve(nested, From(created.GetValueOrDefault(creation)));
            }
            else if(!followedRuns.Contains(function) && !handed.ContainsKey(function))
            {
                Start(function, From(created.GetValueOrDefault(creation)));
            }
        }

        foreach(var (function, sites) in handed)
        {
            Start(function, From(sites));
        }

        Holdings From(List<(FlowBlock Block, Holdings After)>? sites)
        {
            return sites is null ? anywhere
                : sites.Select(site => Following(site.Block).Aggregate(site.After, (state, block) => Throughout(state, within[block]))).Aggregate(Throughout);
        }
    }

    private IEnumerable<object> HandedAt(Expression node, Holdings state)
    {
        return !IsOrdered || followed.Contains(node) || runWhereHanded.Contains(node) || node is not (LambdaExpression or FunctionReferenceExpression or LocalReferenceExpression) ? []
            : FunctionsOf(state, node).Select(held => held.Source is FunctionReferenceExpression group ? CalledMember.ClosedAt(group, null).First().LocalFunction : held.Source)
                .OfType<object>().Where(written.ContainsKey).Distinct(ReferenceEqualityComparer.Instance);
    }

    private void Start(object function, Holdings captured)
    {
        var entry = IsAwaited(captured) ? captured : Known(SeenBy(function, Seen(captured)));
        var known = starts.TryGetValue(function, out var found) ? found : starts[function] = [];

        if(known.Count == StartsFollowed || !known.Add(entry))
        {
            return;
        }

        var outer = (here, isLive, isUnfollowed);
        (here, isLive, isUnfollowed) = (null, false, true);
        Solve(written[function], entry);
        (here, isLive, isUnfollowed) = outer;
    }

    private Holdings Throughout(Holdings left, Holdings right)
    {
        if(!IsOrdered || ReferenceEquals(left, right) || IsAwaited(left) || IsAwaited(right))
        {
            return Join(left, right);
        }

        return left.Keys.Union(right.Keys).Where(local => !IsUnchanged(left, right, local)).Aggregate(left, (both, local) => both.SetItem(local, local is FunctionSlot || ReferenceEquals(local, HandedOver)
            ? HeldBy(left, local).Union(HeldBy(right, local)) : HeldBy(left, local).Intersect(HeldBy(right, local))));
    }

    private sealed class Reads(Reads? outer)
    {
        private readonly Dictionary<Expression, ImmutableHashSet<Held>> found = new(ReferenceEqualityComparer.Instance);

        private Reads? Outer { get; } = outer;

        public ImmutableHashSet<Held>? At(Expression read)
        {
            for(var reads = this; reads is not null; reads = reads.Outer)
            {
                if(reads.found.TryGetValue(read, out var held))
                {
                    return held;
                }
            }

            return null;
        }

        public void Set(Expression read, ImmutableHashSet<Held> held)
        {
            found[read] = held;
        }

        public bool Add(Expression read, ImmutableHashSet<Held> held)
        {
            var before = found.GetValueOrDefault(read, Held.Nothing);
            var after = before.Union(held);
            found[read] = after;
            return after.Count != before.Count;
        }
    }
}
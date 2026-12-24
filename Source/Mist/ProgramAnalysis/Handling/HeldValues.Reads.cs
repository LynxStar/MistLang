using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What each read finds. While a body or one run of a function is solved, a read answers for that run alone, so what one run
/// of a function stores or returns is not mixed with another. The body is judged by the reads of all runs in the last round.
/// A function with no run the pass follows is judged by what holds at every point after it is handed on, or created where it
/// is not: it may run at any of them or at none, and refusing on what only some of them hold would refuse a valid program. Those
/// points go on past the end of the run that hands it on, in every body around that run, and count each place inside a later
/// call where code that is not followed may run.
/// </summary>
internal sealed partial class HeldValues
{
    private const int StartsFollowed = 8;
    private const int PlacesFollowed = 16;

    private readonly Reads known = new(null);
    private readonly HashSet<object> followedRuns = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> runWhereHanded = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<Holdings>> starts = new(ReferenceEqualityComparer.Instance);
    private Reads judged = new(null);
    private Reads judgedSurely = new(null);
    private Reads? frame;
    private Met? met;
    private bool isUnfollowed;

    private ImmutableHashSet<Held>? ReadAt(Expression read)
    {
        if(isSure || (IsOrdered && frame is null))
        {
            var sure = isApart ? null : judgedSurely.At(read);
            return frame?.At(read) ?? (isSure ? sure : judged.At(read)?.Union(sure ?? Held.Nothing) ?? sure);
        }

        return frame?.At(read) ?? (IsOrdered ? judged.At(read) : null) ?? known.At(read);
    }

    private void Read(Expression read, ImmutableHashSet<Held> held)
    {
        frame?.Set(read, held);

        if(isSure)
        {
            _ = !isRunningOthers && judgedSurely.Add(read, held);
        }
        else if(!isRunningOthers)
        {
            grew |= known.Add(read, held);
            _ = IsOrdered && judged.Add(read, held);
        }
    }

    private Body? SolveNested(FlowGraph graph, FlowSolution<Holdings> solution)
    {
        var mayRunOthers = IsOrdered && (written.Count > 0 || (solution.ReachesExit && HeldBy(solution.AtExit, HandedOver).Contains(new Held(OthersRan))));

        if(isRunningOthers || isSure || (graph.Nested.Count == 0 && !mayRunOthers))
        {
            return null;
        }

        var within = new Dictionary<FlowBlock, Holdings>(ReferenceEqualityComparer.Instance);
        var beyond = new Dictionary<FlowBlock, HashSet<FlowBlock>>(ReferenceEqualityComparer.Instance);
        var created = new Dictionary<object, List<(FlowBlock Block, Holdings After)>>(ReferenceEqualityComparer.Instance);
        var handed = new Dictionary<object, List<(FlowBlock Block, Holdings After)>>(ReferenceEqualityComparer.Instance);
        var runs = new List<(Summary Run, FlowBlock Block, Holdings After)>();
        var amid = new List<Holdings>();

        foreach(var block in graph.Blocks.Where(solution.Reaches))
        {
            var state = solution.At(block);
            var states = new List<Holdings> { state };
            var metAt = new List<Met>();

            foreach(var step in block.Steps)
            {
                metAt.Add(met = new Met([], [], []));
                state = Transfer(state, step);
                states.Add(state);
            }

            met = null;
            var after = state;

            for(var i = block.Steps.Count - 1; i >= 0; i--)
            {
                after = Throughout(after, states[i + 1]);
                runs.AddRange(metAt[i].Runs.Select(run => (run, block, after)));
                after = metAt[i].Amid.Aggregate(after, Throughout);
                runs.AddRange(metAt[i].Handed.Select(run => (run, block, after)));
                amid.AddRange(metAt[i].Amid);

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

        if(!IsOrdered)
        {
            foreach(var (creation, nested) in graph.Nested)
            {
                _ = Solve(nested, from(created.GetValueOrDefault(creation)));
            }

            return null;
        }

        var kept = graph.Nested.Keys.Select(creation => (Creation: creation, Function: creation is LocalFunctionStatement local ? local.Function : creation))
            .Where(nested => !followedRuns.Contains(nested.Function) && !handed.ContainsKey(nested.Function));

        return new Body(frame, [.. kept.Select(nested => (nested.Function, from(created.GetValueOrDefault(nested.Creation)))), .. handed.Select(function => (function.Key, from(function.Value)))],
            [.. runs.Select(ran => (ran.Run, following(ran.Block, ran.After)))], Distinct(amid));

        Holdings from(List<(FlowBlock Block, Holdings After)>? sites)
        {
            return sites is null ? anywhere : sites.Select(site => following(site.Block, site.After)).Aggregate(Throughout);
        }

        Holdings following(FlowBlock block, Holdings after)
        {
            var later = beyond.TryGetValue(block, out var found) ? found : beyond[block] = Following(block);

            return later.Aggregate(after, (state, next) => Throughout(state, within[next]));
        }
    }

    private IReadOnlyList<Holdings> Distinct(IEnumerable<Holdings> amid)
    {
        var places = amid.Select(state => Known(state.RemoveRange(state.Keys.Where(local => IsBeside(local) || (local is not FieldSlot && !IsValue(local)))))).Distinct<Holdings>(ReferenceEqualityComparer.Instance).ToList();

        return places.Count <= PlacesFollowed ? places : [.. places.Take(PlacesFollowed), places.Skip(PlacesFollowed).Aggregate(Throughout)];
    }

    private void Meet(Holdings state)
    {
        if(met is not null && !isRunningOthers && !IsAwaited(state))
        {
            met.Amid.Add(state);
        }
    }

    private void StartHanded(Body? outermost)
    {
        var pending = new Queue<(Body? Body, object? Function, Holdings After)>([(outermost, null, Holdings.Empty)]);

        while(pending.TryDequeue(out var around))
        {
            foreach(var (function, after) in around.Body?.Handed ?? [])
            {
                var lasting = Lasting(after, around.Function, around.After);
                pending.Enqueue((Start(function, lasting, around.Body!.Frame), function, lasting));
            }

            foreach(var (run, after) in around.Body?.Runs ?? [])
            {
                var lasting = Lasting(after, around.Function, around.After);

                if(IsNewStart(run, IsAwaited(lasting) ? lasting : Known(Bare(Seen(lasting)))))
                {
                    pending.Enqueue((run.Body, run.Of.Function, lasting));
                }
            }
        }
    }

    private Holdings Lasting(Holdings after, object? function, Holdings afterRun)
    {
        return function is null ? after : Throughout(after, afterRun).SetItems(after.Where(entry => reachOf[function].Own.Contains(NameOf(entry.Key))));
    }

    private IEnumerable<object> HandedAt(Expression node, Holdings state)
    {
        return !IsOrdered || followed.Contains(node) || runWhereHanded.Contains(node) || node is not (LambdaExpression or FunctionReferenceExpression or LocalReferenceExpression) ? []
            : FunctionsOf(state, node).Select(held => held.Source is FunctionReferenceExpression group ? CalledMember.ClosedAt(group, null).First().LocalFunction : held.Source)
                .OfType<object>().Where(written.ContainsKey).Distinct(ReferenceEqualityComparer.Instance);
    }

    private Body? Start(object function, Holdings captured, Reads? around)
    {
        var entry = IsAwaited(captured) ? captured : Known(SeenBy(function, Bare(Seen(captured))));

        if(!IsNewStart(function, entry))
        {
            return null;
        }

        var outer = (here, isLive, isUnfollowed, frame);
        (here, isLive, isUnfollowed, frame) = (null, false, true, around);
        var body = Solve(written[function], entry);
        (here, isLive, isUnfollowed, frame) = outer;
        return body;
    }

    private bool IsNewStart(object started, Holdings entry)
    {
        var begun = starts.TryGetValue(started, out var found) ? found : starts[started] = [];

        return begun.Count < StartsFollowed && begun.Add(entry);
    }

    private Holdings Throughout(Holdings left, Holdings right)
    {
        if(!IsOrdered || ReferenceEquals(left, right) || IsAwaited(left) || IsAwaited(right))
        {
            return Join(left, right);
        }

        var both = left;

        foreach(var local in left.Keys.Union(right.Keys).Where(local => !IsUnchanged(left, right, local)))
        {
            var (before, after) = (HeldBy(left, local), HeldBy(right, local));

            if(local is not FunctionSlot)
            {
                both = ReferenceEquals(local, HandedOver) ? LetGoOf(both, after) : both.SetItem(local, before.Intersect(after));
            }
            else if(!before.SetEquals(after))
            {
                both = LetGoOf(both.SetItem(local, [new Held(Held.Anything)]), before.Union(after).Where(held => held.Source is Expression));
            }
        }

        return both;
    }

    private sealed record Body(Reads? Frame, IReadOnlyList<(object Function, Holdings After)> Handed, IReadOnlyList<(Summary Run, Holdings After)> Runs, IReadOnlyList<Holdings> Amid);

    private sealed record Met(List<Summary> Runs, List<Summary> Handed, List<Holdings> Amid);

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
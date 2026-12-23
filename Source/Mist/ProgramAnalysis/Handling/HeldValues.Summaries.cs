using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;
using Moves = System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a function leaves is solved once in each round for each run and each state it can see, so functions that call one
/// another cost no more than their number. A call of one that is still being solved takes what the last round found. Before
/// anything is found, what follows the call is <see cref="Awaited"/> and says nothing: taking the function to change nothing
/// would report what it goes on to take away. Only when no round finds more does a function that never returns count as one
/// that changes nothing. One reached through too many others waits for the end of the round, so the stack stays small. Each
/// function has a state of its own, and past <see cref="StatesFollowed"/> more in one body the rest are joined, since functions
/// that hand functions to one another can meet as many states as there are sets of them.
/// </summary>
internal sealed partial class HeldValues
{
    private const int DepthFollowed = 32;
    private const int StatesFollowed = 256;

    private static readonly LocalVariable Pending = new("", ErrorType.Instance);
    private static readonly Holdings Awaited = Holdings.Empty.Add(Pending, Held.Nothing);

    private readonly Dictionary<FunctionRun, List<Summary>> summaries = [];
    private readonly Dictionary<(FunctionRun Of, Holdings Entry), Summary> solvedFrom = [];
    private readonly Dictionary<Holdings, Holdings> entries = new(new SameHoldings());
    private readonly Stack<Summary> deferred = new();
    private readonly HashSet<object> captured = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> shared = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, (HashSet<object> Names, HashSet<object> Functions)> readsOf = new(ReferenceEqualityComparer.Instance);
    private bool isAwaited;
    private bool isSettling;
    private int round;
    private int depth;
    private int extraStates;

    private void SolveInRounds(FlowGraph graph)
    {
        do
        {
            isSettling = isAwaited && !grew;
            (grew, isAwaited) = (false, false);
            round++;
            Solve(graph, entered);

            while(deferred.TryPop(out var summary))
            {
                Solve(summary);
            }
        }
        while(grew || isAwaited);
    }

    private bool IsAwaited(Holdings state)
    {
        return IsOrdered && state.ContainsKey(Pending);
    }

    private void FindWritten(FlowGraph graph)
    {
        foreach(var (creation, nested) in graph.Nested)
        {
            var function = creation is LocalFunctionStatement local ? local.Function : creation;
            written[function] = nested;
            FindWritten(nested);

            if(IsOrdered)
            {
                Capture(function, creation);
            }
        }
    }

    private void Capture(object function, object creation)
    {
        var inside = BodyWalker.DescendantsAndSelf(creation).ToList();
        var own = Captures.OwnNames([], inside).Select(Named).ToHashSet(ReferenceEqualityComparer.Instance);

        var names = inside.OfType<LocalReferenceExpression>().Select(reference => Named(reference.Local)).ToHashSet(ReferenceEqualityComparer.Instance);
        captured.UnionWith(names.Where(name => !own.Contains(name)));

        var calls = inside.SelectMany(node => CalledMember.ClosedAt(node, enclosing)).Select(called => called.LocalFunction).OfType<object>();
        readsOf[function] = (names, calls.ToHashSet(ReferenceEqualityComparer.Instance));
    }

    private Holdings SeenBy(object function, Holdings entry)
    {
        var names = new HashSet<object>(shared, ReferenceEqualityComparer.Instance);
        var functions = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([function, .. HeldBy(entry, HandedOver).Select(held => held.Source), .. shared.SelectMany(heldBy)]);

        while(pending.TryPop(out var next))
        {
            if(next is FunctionReferenceExpression group && CalledMember.ClosedAt(group, null).First().LocalFunction is { } local)
            {
                pending.Push(local);
            }
            else if(functions.Add(next) && readsOf.TryGetValue(next, out var reads))
            {
                foreach(var found in reads.Functions.Concat(reads.Names.Where(names.Add).SelectMany(heldBy)))
                {
                    pending.Push(found);
                }
            }
        }

        return entry.RemoveRange(entry.Keys.Where(local => !ReferenceEquals(local, HandedOver) && !names.Contains(local is FunctionSlot slot ? slot.Named : Named(local))));

        IEnumerable<object> heldBy(object name)
        {
            return HeldBy(entry, SlotOf(name)).Select(held => held.Source);
        }
    }

    private Holdings Seen(Holdings state)
    {
        var bare = isRunningOthers ? WithoutFields(state).Remove(HandedOver) : WithoutFields(state);

        return bare.RemoveRange(bare.Where(entry => !IsSeen(entry.Key) || HeldBy(bare, entry.Key).SetEquals(HeldBy(Holdings.Empty, entry.Key))).Select(entry => entry.Key));
    }

    private bool IsSeen(LocalVariable local)
    {
        var name = local is FunctionSlot slot ? slot.Named : Named(local);

        return ReferenceEquals(local, HandedOver) || captured.Contains(name) || shared.Contains(name);
    }

    private Holdings Within(Holdings state, object function, CalledMember called, Holdings entry, RunAt? run)
    {
        if(IsAwaited(state) || !written.ContainsKey(function))
        {
            return state;
        }

        if(LeftBy(new FunctionRun(function, isLive && (run is not null || function is AsyncBlockExpression), isRunningOthers, run), Known(entry)) is not { } left)
        {
            return Awaited;
        }

        state = LetGoOf(Moved(state, left.Moves, called), left.LetGo);

        return left.LetGo.Contains(new Held(OthersRan)) ? MayRun(state) : state;
    }

    private Leaving? LeftBy(FunctionRun run, Holdings entry)
    {
        var summary = SummaryOf(run, entry);

        if(summary.Round != round && depth < DepthFollowed)
        {
            Solve(summary);
        }
        else if(summary.Round != round || summary.IsRunning)
        {
            summary.IsAssumed = true;
            deferred.Push(summary);
        }

        if(summary.Exit is null && !isSettling)
        {
            isAwaited = true;
            return null;
        }

        return summary.Left ?? LeavingAt(Holdings.Empty);
    }

    private Leaving LeavingAt(Holdings exit)
    {
        return new Leaving(LeftBy(exit), HeldBy(exit, HandedOver));
    }

    private void Solve(Summary summary)
    {
        if(summary.Round == round)
        {
            return;
        }

        var outer = (running, here, isLive, isRunningOthers);
        (running, here, isLive, isRunningOthers) = (written[summary.Of.Function], summary.Of.Run, summary.Of.IsLive, summary.Of.IsRunningOthers);
        (summary.Round, summary.IsRunning) = (round, true);
        depth++;
        var solution = FlowSolution<Holdings>.Solve(running, this, summary.Entry);
        depth--;
        (running, here, isLive, isRunningOthers) = outer;
        Settle(summary, solution.ReachesExit ? solution.AtExit : Holdings.Empty);
        (summary.IsRunning, summary.IsAssumed) = (false, false);
    }

    private void Settle(Summary summary, Holdings exit)
    {
        if(IsAwaited(exit))
        {
            return;
        }

        exit = exit.RemoveRange(exit.Keys.Where(slot => slot is not FieldSlot && !ReferenceEquals(slot, HandedOver)));
        var joined = summary.Exit is { } known ? Join(known, exit) : exit;

        if(summary.Exit is null || !Same(summary.Exit, joined))
        {
            (summary.Exit, summary.Left) = (joined, LeavingAt(joined));
            grew |= summary.IsAssumed;
        }
    }

    private Holdings Known(Holdings entry)
    {
        return entries.TryGetValue(entry, out var known) ? known : entries[entry] = entry;
    }

    private Summary SummaryOf(FunctionRun run, Holdings entry)
    {
        if(solvedFrom.TryGetValue((run, entry), out var summary))
        {
            return summary;
        }

        var seen = Known(SeenBy(run.Function, entry));

        return solvedFrom[(run, entry)] = ReferenceEquals(seen, entry) ? Entering(run, entry) : SummaryOf(run, seen);
    }

    private Summary Entering(FunctionRun run, Holdings entry)
    {
        var known = summaries.TryGetValue(run, out var found) ? found : summaries[run] = [];

        if(known.Count == 0 || (known.Count < RunsFollowed && extraStates < StatesFollowed))
        {
            extraStates += known.Count == 0 ? 0 : 1;
            known.Add(new Summary(run, entry));
            return known[^1];
        }

        var joined = Join(known[^1].Entry, entry);
        grew |= !Same(known[^1].Entry, joined);
        known[^1].Entry = joined;
        return known[^1];
    }

    private sealed class SameHoldings : IEqualityComparer<Holdings>
    {
        public bool Equals(Holdings? left, Holdings? right)
        {
            return ReferenceEquals(left, right) || (left is not null && right is not null && AreSame(left, right));
        }

        public int GetHashCode(Holdings holdings)
        {
            return holdings.Aggregate(0, (hash, entry) => hash ^ HashCode.Combine(entry.Key, entry.Value.Count));
        }
    }

    private sealed record FunctionRun(object Function, bool IsLive, bool IsRunningOthers, RunAt? Run);

    private sealed record Leaving(Moves Moves, ImmutableHashSet<Held> LetGo);

    private sealed class Summary(FunctionRun of, Holdings entry)
    {
        public FunctionRun Of { get; } = of;

        public Holdings Entry { get; set; } = entry;

        public Holdings? Exit { get; set; }

        public Leaving? Left { get; set; }

        public int Round { get; set; }

        public bool IsRunning { get; set; }

        public bool IsAssumed { get; set; }
    }
}
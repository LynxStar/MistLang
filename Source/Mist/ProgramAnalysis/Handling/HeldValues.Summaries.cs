using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a function leaves is solved once in each round for each run and each state it can see, so functions that call one
/// another cost no more than their number. A call of one that is still being solved takes what the last round found. Before
/// anything is found, what follows the call is <see cref="Awaited"/> and says nothing: taking the function to change nothing
/// would report what it goes on to take away. Only when no round finds more does a function that never returns count as one
/// that changes nothing. One reached through too many others waits for the end of the round, so the stack stays small.
/// </summary>
internal sealed partial class HeldValues
{
    private const int DepthFollowed = 32;

    private static readonly LocalVariable Pending = new("", ErrorType.Instance);
    private static readonly Holdings Awaited = Holdings.Empty.Add(Pending, Held.Nothing);

    private readonly Dictionary<FunctionRun, List<Summary>> summaries = [];
    private readonly Stack<Summary> deferred = new();
    private readonly HashSet<object> captured = new(ReferenceEqualityComparer.Instance);
    private bool isAwaited;
    private bool isSettling;
    private int round;
    private int depth;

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
            written[creation is LocalFunctionStatement local ? local.Function : creation] = nested;
            FindWritten(nested);

            if(IsOrdered)
            {
                Capture(creation);
            }
        }
    }

    private void Capture(object creation)
    {
        var inside = BodyWalker.DescendantsAndSelf(creation).ToList();
        var own = Captures.OwnNames([], inside).Select(Named).ToHashSet(ReferenceEqualityComparer.Instance);

        captured.UnionWith(inside.OfType<LocalReferenceExpression>().Select(reference => Named(reference.Local)).Where(name => !own.Contains(name)));
    }

    private Holdings Seen(Holdings state)
    {
        var bare = WithoutFields(state);

        return bare.RemoveRange(bare.Where(entry => !IsSeen(entry.Key) || HeldBy(bare, entry.Key).SetEquals(HeldBy(Holdings.Empty, entry.Key))).Select(entry => entry.Key));
    }

    private bool IsSeen(LocalVariable local)
    {
        return ReferenceEquals(local, HandedOver) || captured.Contains(local is FunctionSlot slot ? slot.Named : Named(local));
    }

    private Holdings Within(Holdings state, object function, CalledMember called, Holdings entry, RunAt? run)
    {
        if(IsAwaited(state) || !written.ContainsKey(function))
        {
            return state;
        }

        var summary = SummaryOf(new FunctionRun(function, isLive && (run is not null || function is AsyncBlockExpression), isRunningOthers, run), entry);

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
            return Awaited;
        }

        var exit = summary.Exit ?? Holdings.Empty;
        var letGo = HeldBy(exit, HandedOver);
        state = LetGoOf(Moved(state, LeftBy(exit), called), letGo);

        return letGo.Contains(new Held(OthersRan)) ? MayRun(state) : state;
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
            summary.Exit = joined;
            grew |= summary.IsAssumed;
        }
    }

    private Summary SummaryOf(FunctionRun run, Holdings entry)
    {
        var known = summaries.TryGetValue(run, out var found) ? found : summaries[run] = [];

        if(known.Find(summary => Same(summary.Entry, entry)) is { } same)
        {
            return same;
        }

        if(known.Count < RunsFollowed)
        {
            known.Add(new Summary(run, entry));
            return known[^1];
        }

        var joined = Join(known[^1].Entry, entry);
        grew |= !Same(known[^1].Entry, joined);
        known[^1].Entry = joined;
        return known[^1];
    }

    private sealed record FunctionRun(object Function, bool IsLive, bool IsRunningOthers, RunAt? Run);

    private sealed class Summary(FunctionRun of, Holdings entry)
    {
        public FunctionRun Of { get; } = of;

        public Holdings Entry { get; set; } = entry;

        public Holdings? Exit { get; set; }

        public int Round { get; set; }

        public bool IsRunning { get; set; }

        public bool IsAssumed { get; set; }
    }
}
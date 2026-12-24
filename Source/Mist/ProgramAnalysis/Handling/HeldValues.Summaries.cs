using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
/// that hand functions to one another can meet as many states as there are sets of them. Functions that leave one another
/// different functions in a local or a field do so soonest: past <see cref="RelaysFollowed"/> such states, what the local or the
/// field holds is unknown to the next.
/// </summary>
internal sealed partial class HeldValues
{
    private const int DepthFollowed = 32;
    private const int StatesFollowed = 256;
    private const int RelaysFollowed = 16;

    private static readonly LocalVariable Pending = new("", ErrorType.Instance);
    private static readonly Holdings Awaited = Holdings.Empty.Add(Pending, Held.Nothing);

    private readonly Dictionary<FunctionRun, List<Summary>> summaries = [];
    private readonly Dictionary<(FunctionRun Of, Holdings Entry), Summary> solvedFrom = [];
    private readonly Dictionary<Holdings, Holdings> entries = new(new SameHoldings());
    private readonly Stack<Summary> deferred = new();
    private readonly HashSet<object> captured = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> shared = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Reach> reachOf = new(ReferenceEqualityComparer.Instance);
    private bool isAwaited;
    private bool isSettling;
    private int round;
    private int depth;
    private int extraStates;
    private int relayedStates;

    private void SolveInRounds(FlowGraph graph)
    {
        var settled = judged;
        Body? outermostBody;

        do
        {
            isSettling = isAwaited && !grew;
            (grew, isAwaited, isLive) = (false, false, true);
            judged = new Reads(settled);
            starts.Clear();
            enteredThisRound.ForEach(call => entering.Remove(call));
            enteredThisRound.Clear();
            round++;
            outermostBody = Solve(graph, entered, Leave);
            SolveDeferred();
            StartHanded(outermostBody);
            SolveDeferred();
        }
        while(grew || isAwaited);

        Amid = [.. (outermostBody?.Amid ?? []).Select(LeftBy)];
        enteredThisRound.Clear();
    }

    private void SolveDeferred()
    {
        while(deferred.TryPop(out var summary))
        {
            Solve(summary);
        }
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

        var calls = inside.SelectMany(node => CalledMember.ClosedAt(node, enclosing)).ToList();
        var places = inside.OfType<Expression>().Where(IsOwnPlace).ToList();
        var receivers = places.OfType<MemberAccessExpression>().Select(access => access.Receiver).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var isWhole = calls.Exists(called => called.RunsOnInstance && called.Receiver is null)
            || inside.Exists(node => (node is ThisExpression && !receivers.Contains(node)) || node is BackingFieldReferenceExpression or FunctionReferenceExpression { Receiver: null, Method.Modifiers.IsStatic: false });

        reachOf[function] = new Reach(names, own, calls.Select(called => called.LocalFunction).OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance), isWhole ? null : [.. places.Select(PlaceOf)],
            [.. inside.OfType<AssignmentExpression>().SelectMany(Deconstructions.Pairs).Select(pair => pair.Target).OfType<LocalReferenceExpression>().Select(target => target.Local).Where(local => !own.Contains(Named(local)))]);
    }

    private Holdings SeenBy(object function, Holdings entry)
    {
        var names = new HashSet<object>(shared, ReferenceEqualityComparer.Instance);
        var functions = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([function, .. HeldBy(entry, HandedOver).Select(held => held.Source), .. shared.SelectMany(heldBy)]);
        var places = new HashSet<string>(StringComparer.Ordinal);
        var isWhole = pending.Contains(Held.Anything);

        while(pending.TryPop(out var next))
        {
            if(next is FunctionReferenceExpression group)
            {
                if(CalledMember.ClosedAt(group, null).First().LocalFunction is { } local)
                {
                    pending.Push(local);
                }
                else
                {
                    isWhole |= !group.Method.Modifiers.IsStatic;
                }
            }
            else if(functions.Add(next) && reachOf.TryGetValue(next, out var reach))
            {
                isWhole |= reach.Places is null;
                places.UnionWith(reach.Places ?? []);

                foreach(var found in reach.Functions.Concat(reach.Names.Where(names.Add).SelectMany(heldBy)))
                {
                    pending.Push(found);
                }
            }
        }

        return entry.RemoveRange(entry.Keys.Where(local => !ReferenceEquals(local, HandedOver)
            && !(local is FieldSlot place ? isWhole || places.Contains(place.Name.TrimEnd('(', ')')) : names.Contains(NameOf(local)))));

        IEnumerable<object> heldBy(object name)
        {
            return HeldBy(entry, SlotOf(name)).Select(held => held.Source);
        }
    }

    private Holdings Seen(Holdings state)
    {
        var bare = isRunningOthers ? state.Remove(HandedOver) : state;

        return bare.RemoveRange(bare.Where(entry => !IsSeen(entry.Key) || entry.Value.SetEquals(HeldBy(Holdings.Empty, entry.Key))).Select(entry => entry.Key));
    }

    private bool IsSeen(LocalVariable local)
    {
        var name = NameOf(local);

        return local is FieldSlot || ReferenceEquals(local, HandedOver) || captured.Contains(name) || shared.Contains(name);
    }

    private Outcome Within(Holdings state, object function, CalledMember called, Holdings entry, RunAt? run, bool isKept = false)
    {
        if(IsAwaited(state) || !written.ContainsKey(function))
        {
            return new Outcome(state, null);
        }

        if(!isRunningOthers)
        {
            grew |= followedRuns.Add(function) && starts.ContainsKey(function);
        }

        var isLiveRun = isLive && !isRunningOthers && (run is not null || isKept || function is AsyncBlockExpression);

        if(SolvedBy(new FunctionRun(function, isLiveRun, isRunningOthers, run), Known(entry)) is not { } summary)
        {
            return new Outcome(Awaited, null);
        }

        if(!isRunningOthers && met is not null)
        {
            (isHanded ? met.Handed : met.Runs).Add(summary);

            foreach(var amid in summary.Body?.Amid ?? [])
            {
                Meet(state.SetItems(amid.Select(entry => KeyValuePair.Create(entry.Key, IsRelayed(entry.Key) || IsOfFunctions(entry.Key) ? entry.Value : Brought(called, entry.Value)))));
            }
        }

        foreach(var (local, held) in summary.Exit ?? Holdings.Empty)
        {
            state = ReferenceEquals(local, HandedOver) ? LetGoOf(state, held)
                : IsRelayed(local) || IsOfFunctions(local) ? state.SetItem(local, held)
                : HeldBy(state, local).SetEquals(held) ? local is FieldSlot ? state.SetItem(local, held) : state
                : local is FieldSlot ? state.SetItem(local, Brought(called, held))
                : Set(state, local, Brought(called, held), mayKeep: false);
        }

        return new Outcome(state, Brought(called, summary.Returned));
    }

    private ImmutableHashSet<Held> Brought(CalledMember called, ImmutableHashSet<Held> held)
    {
        return called.LocalFunction is null ? held : [.. held.SelectMany(value => value.Source is InstancePart ? [value] : Mapped(called, value.Source, value.OnlyIf))];
    }

    private Summary? SolvedBy(FunctionRun run, Holdings entry)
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

        return summary;
    }

    private Leaving? LeftBy(FunctionRun run, Holdings entry)
    {
        return SolvedBy(run, entry) is not { } summary ? null : summary.Left ?? LeavingAt(Holdings.Empty);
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

        var outer = (here, isLive, isRunningOthers, isUnfollowed);
        (here, isLive, isRunningOthers, isUnfollowed) = (summary.Of.Run, summary.Of.IsLive, summary.Of.IsRunningOthers, false);
        (summary.Round, summary.IsRunning) = (round, true);
        depth++;
        summary.Body = Solve(written[summary.Of.Function], summary.Entry, solution => Settle(summary, solution));
        depth--;
        (here, isLive, isRunningOthers, isUnfollowed) = outer;
    }

    private void Settle(Summary summary, FlowSolution<Holdings> solution)
    {
        var exit = solution.ReachesExit ? solution.AtExit : Holdings.Empty;

        if(!IsAwaited(exit))
        {
            var own = reachOf[summary.Of.Function].Own;
            exit = exit.RemoveRange(exit.Keys.Where(local => (local is FunctionSlot && !IsRelayed(local)) || (local is not FieldSlot && own.Contains(NameOf(local)))));
            var joined = summary.Exit is { } known ? Join(known, exit) : exit;
            var returned = summary.Returned.Union(ReturnedFrom(summary.Of.Function));

            if(summary.Exit is null || !Same(summary.Exit, joined) || returned.Count != summary.Returned.Count)
            {
                (summary.Exit, summary.Left, summary.Returned) = (joined, LeavingAt(joined), returned);
                grew |= summary.IsAssumed;
            }
        }

        (summary.IsRunning, summary.IsAssumed) = (false, false);
    }

    private ImmutableHashSet<Held> ReturnedFrom(object function)
    {
        return function switch
        {
            Method { Body: { } body } => ReturnedBy(body),
            LambdaExpression lambda when((object?)lambda.Body ?? lambda.Result) is { } result => ReturnedBy(result),
            AsyncBlockExpression block => ReturnedBy(block.Body),
            _ => Held.Nothing,
        };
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

        if(relayedStates >= RelaysFollowed && summaries.TryGetValue(run, out var known) && !known.Exists(solved => ReferenceEquals(solved.Entry, seen)))
        {
            seen = Known(WithoutRelays(seen));
        }

        return solvedFrom[(run, entry)] = ReferenceEquals(seen, entry) ? Entering(run, entry) : SummaryOf(run, seen);
    }

    private Summary Entering(FunctionRun run, Holdings entry)
    {
        var known = summaries.TryGetValue(run, out var found) ? found : summaries[run] = [];

        if(known.Count == 0 || (known.Count < RunsFollowed && extraStates < StatesFollowed))
        {
            extraStates += known.Count == 0 ? 0 : 1;
            relayedStates += known.Count > 0 && entry.Keys.Any(IsRelay) ? 1 : 0;
            known.Add(new Summary(run, entry));
            return known[^1];
        }

        var joined = Join(known[^1].Entry, entry);
        grew |= !Same(known[^1].Entry, joined);
        known[^1].Entry = joined;
        return known[^1];
    }

    private bool IsRelay(LocalVariable local)
    {
        return IsRelayed(local) || IsOfFunctions(local);
    }

    private Holdings WithoutRelays(Holdings entry)
    {
        return entry.Where(relay => IsRelay(relay.Key)).Aggregate(entry, (current, relay) => IsOfFunctions(relay.Key) ? current.SetItem(relay.Key, Held.Nothing)
            : LetGoOf(current.SetItem(relay.Key, [new Held(Held.Anything)]), relay.Value.Where(held => held.Source is Expression && MayReachInstance(held.Source))));
    }

    private bool MayReachInstance(object function)
    {
        var found = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<object>([function]);

        while(pending.TryPop(out var next))
        {
            var named = next is FunctionReferenceExpression group ? CalledMember.ClosedAt(group, null).First().LocalFunction : next;

            if(named is null || !reachOf.TryGetValue(named, out var reach) || reach.Places is not { Count: 0 } || reach.Names.Any(IsFunction))
            {
                return named is not null || !((FunctionReferenceExpression)next).Method.Modifiers.IsStatic;
            }

            foreach(var called in found.Add(named) ? reach.Functions : [])
            {
                pending.Push(called);
            }
        }

        return false;
    }

    private static bool IsFunction(object name)
    {
        return name is LocalVariable { Type: IFunctionType } or Parameter { Type: IFunctionType };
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

    private sealed record Reach(HashSet<object> Names, HashSet<object> Own, HashSet<object> Functions, HashSet<string>? Places, IReadOnlyList<LocalVariable> Assigned);

    private sealed record Leaving(Moves Moves, ImmutableHashSet<Held> LetGo);

    private sealed class Summary(FunctionRun of, Holdings entry)
    {
        public FunctionRun Of { get; } = of;

        public Holdings Entry { get; set; } = entry;

        public Holdings? Exit { get; set; }

        public Leaving? Left { get; set; }

        public Body? Body { get; set; }

        public ImmutableHashSet<Held> Returned { get; set; } = Held.Nothing;

        public int Round { get; set; }

        public bool IsRunning { get; set; }

        public bool IsAssumed { get; set; }
    }
}
using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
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
/// that hand functions to one another can meet as many states as there are sets of them.
/// </summary>
internal sealed partial class HeldValues
{
    private const int DepthFollowed = 32;
    private const int StatesFollowed = 256;
    private const int SureFollowed = 16;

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
    private int sureStates;
    private int sureVariants;

    private void SolveInRounds(FlowGraph graph)
    {
        var (settled, settledSurely) = (judged, judgedSurely);
        Body? outermostBody;

        do
        {
            isSettling = isAwaited && !grew;
            (grew, isAwaited, isLive) = (false, false, true);
            (judged, judgedSurely) = (new Reads(settled), new Reads(settledSurely));
            ranSurely.Clear();
            starts.Clear();
            enteredThisRound.ForEach(call => entering.Remove(call));
            enteredThisRound.Clear();
            ranKept.Clear();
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

        reachOf[function] = new Reach(names, own, calls.Select(called => called.LocalFunction).OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance), isWhole ? null : [.. places.Select(PlaceOf)], [.. inside.SelectMany(LocalsWrittenAt).Where(name => !own.Contains(name))]);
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
            && !(local is FieldSlot place ? isWhole || place.Name is Unsure || places.Contains(place.Name.TrimEnd(OfSure)) : names.Contains(NameOf(local)))));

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

    private Outcome Within(Holdings state, object function, CalledMember called, Holdings entry, RunAt? run)
    {
        if(IsAwaited(state) || !written.ContainsKey(function))
        {
            return new Outcome(state, null);
        }

        if(!isRunningOthers && !isSure)
        {
            grew |= followedRuns.Add(function) && starts.ContainsKey(function);
        }

        var isLiveRun = isLive && !isRunningOthers && (run is not null || isSure || function is AsyncBlockExpression);
        var asked = new FunctionRun(function, isLiveRun, isRunningOthers, run, isSure);
        entry = Known(WithoutRenewed(function, entry));

        if(isSure && sureStates == RunsFollowed && !solvedFrom.ContainsKey((asked, entry)))
        {
            return new Outcome(MadeUnsure(state), null);
        }

        if(SolvedBy(asked, entry) is not { } summary)
        {
            return new Outcome(Awaited, null);
        }

        if(!isRunningOthers && met is not null)
        {
            (isHanded ? met.Handed : met.Runs).Add(summary);

            foreach(var amid in summary.Body?.Amid ?? [])
            {
                Meet(state.SetItems(amid.Select(entry => KeyValuePair.Create(entry.Key, Brought(called, entry.Value)))));
            }
        }

        var before = state;
        state = WithoutLeft(state);

        foreach(var (local, held) in (summary.Exit ?? Holdings.Empty).OrderBy(entry => IsBeside(entry.Key)))
        {
            state = ReferenceEquals(local, HandedOver) ? LetGoOf(state, held)
                : IsBeside(local) ? state.SetItem(local, BroughtSurely(called, before, held))
                : HeldBy(state, local).SetEquals(held) ? local is FieldSlot ? state.SetItem(local, held) : state
                : local is FieldSlot ? state.SetItem(local, Brought(called, held))
                : Set(state, local, Brought(called, held), mayKeep: false);
        }

        return new Outcome(IsUnsure(summary.Entry) ? MadeUnsure(state) : state, Brought(called, summary.Returned));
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

        var outer = (here, isLive, isRunningOthers, isUnfollowed, isSure);
        (here, isLive, isRunningOthers, isUnfollowed, isSure) = (summary.Of.Run, summary.Of.IsLive, summary.Of.IsRunningOthers, false, summary.Of.IsSure);
        (summary.Round, summary.IsRunning) = (round, true);
        depth++;
        summary.Body = Solve(written[summary.Of.Function], summary.Entry, solution => Settle(summary, solution));
        depth--;
        (here, isLive, isRunningOthers, isUnfollowed, isSure) = outer;
    }

    private void Settle(Summary summary, FlowSolution<Holdings> solution)
    {
        var exit = solution.ReachesExit ? solution.AtExit : Holdings.Empty;

        if(!IsAwaited(exit))
        {
            var own = reachOf[summary.Of.Function].Own;
            exit = exit.RemoveRange(exit.Keys.Where(local => local is FunctionSlot or LeftSlot || ((IsValue(local) || local is SureSlot) && own.Contains(NameOf(local)))));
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

        return solvedFrom[(run, entry)] = ReferenceEquals(seen, entry) ? Entering(run, entry) : SummaryOf(run, seen);
    }

    private Summary Entering(FunctionRun run, Holdings entry)
    {
        var known = summaries.TryGetValue(run, out var found) ? found : summaries[run] = [];

        if(run.IsSure)
        {
            sureStates++;
            known.Add(new Summary(run, entry, entry));
            return known[^1];
        }

        var bare = Known(Bare(entry));

        if(known.Exists(solved => ReferenceEquals(solved.Bare, bare)))
        {
            entry = sureVariants < SureFollowed ? entry : Known(MadeUnsure(bare));

            if(known.Find(solved => ReferenceEquals(solved.Entry, entry)) is { } alike)
            {
                return alike;
            }

            sureVariants++;
            known.Add(new Summary(run, entry, bare) { IsVariant = true });
            return known[^1];
        }

        var distinct = known.Count(solved => !solved.IsVariant);

        if(distinct == 0 || (distinct < RunsFollowed && extraStates < StatesFollowed))
        {
            extraStates += distinct == 0 ? 0 : 1;
            known.Add(new Summary(run, entry, bare));
            return known[^1];
        }

        var last = known.FindLast(solved => !solved.IsVariant)!;
        var joined = MadeUnsure(Join(last.Bare, bare));
        grew |= !Same(last.Entry, joined);
        (last.Entry, last.Bare) = (joined, Known(Bare(joined)));
        return last;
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

    private sealed record FunctionRun(object Function, bool IsLive, bool IsRunningOthers, RunAt? Run, bool IsSure = false);

    private sealed record Reach(HashSet<object> Names, HashSet<object> Own, HashSet<object> Functions, HashSet<string>? Places, HashSet<object> Written);

    private sealed record Leaving(Moves Moves, ImmutableHashSet<Held> LetGo);

    private sealed class Summary(FunctionRun of, Holdings entry, Holdings bare)
    {
        public FunctionRun Of { get; } = of;

        public Holdings Entry { get; set; } = entry;

        public Holdings Bare { get; set; } = bare;

        public bool IsVariant { get; init; }

        public Holdings? Exit { get; set; }

        public Leaving? Left { get; set; }

        public Body? Body { get; set; }

        public ImmutableHashSet<Held> Returned { get; set; } = Held.Nothing;

        public int Round { get; set; }

        public bool IsRunning { get; set; }

        public bool IsAssumed { get; set; }
    }
}
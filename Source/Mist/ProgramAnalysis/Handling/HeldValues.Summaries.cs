using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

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

    private static readonly Holdings Awaited = Holdings.Empty with { IsPending = true };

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

    private (EffectSnapshot? Exit, ImmutableArray<FieldChanges> Amid) SolveInRounds(FlowGraph graph)
    {
        var root = new Evaluation(Outermost: graph);
        var (settled, settledSurely) = (judged, judgedSurely);
        Body? outermostBody;
        EffectSnapshot? exit = null;

        do
        {
            isSettling = isAwaited && !grew;
            (grew, isAwaited) = (false, false);
            (judged, judgedSurely) = (new Reads(settled), new Reads(settledSurely));
            ranSurely.Clear();
            starts.Clear();
            enteredThisRound.ForEach(call => entering.Remove(call));
            enteredThisRound.Clear();
            ranKept.Clear();
            round++;
            outermostBody = Solve(root, graph, entered, (_, solution) => exit = IsOrdered && solution.ReachesExit ? Snapshot(solution.AtExit) : null);
            SolveDeferred(root);
            StartHanded(root, outermostBody);
            SolveDeferred(root);
        }
        while(grew || isAwaited);

        enteredThisRound.Clear();
        return (exit, [.. (outermostBody?.Amid ?? []).Select(state => LeftBy(state))]);
    }

    private void SolveDeferred(Evaluation root)
    {
        while(deferred.TryPop(out var summary))
        {
            Solve(root, summary);
        }
    }

    private static bool IsAwaited(Holdings state)
    {
        return state.IsPending;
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

        return entry.RemoveRange(entry.Slots.Keys.Where(local => !ReferenceEquals(local, HandedOver)
            && !(local is InstancePart place ? isWhole || places.Contains(place.Place) : names.Contains(NameOf(local)))));

        IEnumerable<object> heldBy(object name)
        {
            return HeldBy(entry, new FunctionSlot(name)).Select(held => held.Source);
        }
    }

    private Holdings Seen(Evaluation scope, Holdings state)
    {
        var bare = scope.IsRunningOthers ? state.Remove(HandedOver) : state;

        return bare.RemoveRange(bare.Slots.Where(entry => !IsSeen(entry.Key) || entry.Value.SetEquals(HeldBy(Holdings.Empty, entry.Key))).Select(entry => entry.Key));
    }

    private bool IsSeen(object local)
    {
        var name = NameOf(local);

        return local is InstancePart || ReferenceEquals(local, HandedOver) || captured.Contains(name) || shared.Contains(name);
    }

    private Outcome Within(Evaluation scope, Holdings state, object function, CalledMember called, Holdings entry, RunAt? run)
    {
        if(IsAwaited(state) || !written.ContainsKey(function))
        {
            return new Outcome(state, null);
        }

        if(!scope.IsRunningOthers && !scope.IsSure)
        {
            grew |= followedRuns.Add(function) && starts.ContainsKey(function);
        }

        var isLiveRun = scope.IsLive && !scope.IsRunningOthers && (run is not null || scope.IsSure || function is AsyncBlockExpression);
        var asked = new FunctionRun(function, isLiveRun, scope.IsRunningOthers, run, scope.IsSure);
        entry = Known(WithoutRenewed(function, entry));

        if(scope.IsSure && sureStates == RunsFollowed && !solvedFrom.ContainsKey((asked, entry)))
        {
            return new Outcome(MadeUnsure(state), null);
        }

        if(SolvedBy(scope, asked, entry) is not { } summary)
        {
            return new Outcome(Awaited, null);
        }

        if(!scope.IsRunningOthers && scope.Met is not null)
        {
            (scope.IsHanded ? scope.Met.Handed : scope.Met.Runs).Add(summary);

            foreach(var amid in summary.Body?.Amid ?? [])
            {
                Meet(scope, state.SetItems(amid.Slots.Select(entry => KeyValuePair.Create(entry.Key, Brought(scope, called, entry.Value)))));
            }
        }

        var before = state;
        state = WithoutLeft(state);

        foreach(var (local, held) in (summary.Exit ?? Holdings.Empty).Slots.OrderBy(entry => IsBeside(entry.Key)))
        {
            state = ReferenceEquals(local, HandedOver) ? LetGoOf(state, held)
                : IsBeside(local) ? state.SetItem(local, BroughtSurely(called, before, held))
                : HeldBy(state, local).SetEquals(held) ? local is InstancePart ? state.SetItem(local, held) : state
                : local is InstancePart ? state.SetItem(local, Brought(scope, called, held))
                : Set(scope, state, (LocalVariable)local, Brought(scope, called, held), mayKeep: false);
        }

        return new Outcome(summary.Entry.IsUnsure || summary.Exit?.IsUnsure == true ? MadeUnsure(state) : state, Brought(scope, called, summary.Returned));
    }

    private ImmutableHashSet<Held> Brought(Evaluation scope, CalledMember called, ImmutableHashSet<Held> held)
    {
        return called.LocalFunction is null ? held : [.. held.SelectMany(value => value.Source is InstancePart ? [value] : Mapped(scope, called, value.Source, value.OnlyIf))];
    }

    private Summary? SolvedBy(Evaluation scope, FunctionRun run, Holdings entry)
    {
        var summary = SummaryOf(run, entry);

        if(summary.Round != round && depth < DepthFollowed)
        {
            Solve(scope, summary);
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

    private Leaving? LeftFrom(Evaluation scope, FunctionRun run, Holdings entry)
    {
        return SolvedBy(scope, run, entry) is not { } summary ? null : summary.Left ?? LeavingAt(Holdings.Empty);
    }

    private Leaving LeavingAt(Holdings exit, bool includeShared = true)
    {
        return new Leaving(LeftBy(exit, includeShared, local: true), HeldBy(exit, HandedOver));
    }

    private void Solve(Evaluation scope, Summary summary)
    {
        if(summary.Round == round)
        {
            return;
        }

        var nested = new Evaluation(Outermost: scope.Outermost, Here: summary.Of.Run, Frame: scope.Frame, IsLive: summary.Of.IsLive, IsRunningOthers: summary.Of.IsRunningOthers, IsSure: summary.Of.IsSure);
        (summary.Round, summary.IsRunning) = (round, true);
        depth++;
        summary.Body = Solve(nested, written[summary.Of.Function], summary.Entry, (inside, solution) => Settle(inside, summary, solution));
        depth--;
    }

    private void Settle(Evaluation scope, Summary summary, FlowSolution<Holdings> solution)
    {
        var exit = solution.ReachesExit ? solution.AtExit : Holdings.Empty;

        if(!IsAwaited(exit))
        {
            var own = reachOf[summary.Of.Function].Own;
            exit = exit.RemoveRange(exit.Slots.Keys.Where(local => local is FunctionSlot or LeftSlot || ((local is LocalVariable || local is SureSlot) && own.Contains(NameOf(local)))));
            var joined = summary.Exit is { } known ? Join(known, exit) : exit;
            var returned = summary.Returned.Union(ReturnedFrom(scope, summary.Of.Function));

            if(summary.Exit is null || !Same(summary.Exit, joined) || returned.Count != summary.Returned.Count)
            {
                (summary.Exit, summary.Left, summary.Returned) = (joined, LeavingAt(joined), returned);
                grew |= summary.IsAssumed;
            }
        }

        (summary.IsRunning, summary.IsAssumed) = (false, false);
    }

    private ImmutableHashSet<Held> ReturnedFrom(Evaluation scope, object function)
    {
        return function switch
        {
            Method { Body: { } body } => ReturnedBy(scope, body),
            LambdaExpression lambda when((object?)lambda.Body ?? lambda.Result) is { } result => ReturnedBy(scope, result),
            AsyncBlockExpression block => ReturnedBy(scope, block.Body),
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
            return ReferenceEquals(left, right) || (left is not null && right is not null && Same(left, right));
        }

        public int GetHashCode(Holdings holdings)
        {
            return holdings.Slots.Aggregate(HashCode.Combine(holdings.IsUnsure, holdings.IsPending), (hash, entry) => hash ^ HashCode.Combine(entry.Key, entry.Value.Count));
        }
    }

    private sealed record FunctionRun(object Function, bool IsLive, bool IsRunningOthers, RunAt? Run, bool IsSure = false);

    private sealed record Reach(HashSet<object> Names, HashSet<object> Own, HashSet<object> Functions, HashSet<string>? Places, HashSet<object> Written);

    private sealed record Leaving(FieldChanges Moves, ImmutableHashSet<Held> LetGo);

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
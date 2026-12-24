using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// The runs of a function that only a sure place names: a local that a nested function assigns, or a field of the object under
/// construction. Such a run is judged by what is sure where it happens and changes nothing the pass knows otherwise. All that
/// stays of it is the value it leaves in a local no other function writes, and only until anything else may run: the same
/// function run once more may leave another.
/// </summary>
internal sealed partial class HeldValues
{
    private readonly object member;
    private readonly IReadOnlyList<object> roots;
    private readonly List<(string Place, Holdings State)> ranKept = [];
    private readonly Dictionary<object, LeftSlot> lefts = new(ReferenceEqualityComparer.Instance);
    private bool? mayFinishLater;
    private bool isCut;

    private IReadOnlyList<(string Place, Leaving Before)> KeptRuns => [.. ranKept.Select(ran => (ran.Place, LeavingAt(isCut || ranKept.Count == RunsFollowed ? MadeUnsure(ran.State) : ran.State)))];

    private IEnumerable<object> Nodes => roots.SelectMany(BodyWalker.DescendantsAndSelf);

    private bool IsBuiltInSight { get; }

    private bool AreFieldsSure => member is Constructor ? IsBuiltInSight && !MayFinishLater : !IsShifting;

    private bool MayFinishLater => mayFinishLater ??= OnInstance().Any(body => body.IsAsync || body.IsShifting);

    private bool IsAsync => member is Method { Modifiers.IsAsync: true } || Nodes.Any(node =>
        node is AsyncBlockExpression or AsyncExpression or LambdaExpression { IsAsync: true } or LocalFunctionStatement { Function.Modifiers.IsAsync: true });

    private IEnumerable<HeldValues> OnInstance()
    {
        var found = new HashSet<HeldValues>(ReferenceEqualityComparer.Instance) { this };
        var pending = new Stack<HeldValues>([this]);

        while(pending.TryPop(out var body))
        {
            yield return body;

            foreach(var next in body.Nodes.SelectMany(body.CallsAt).Select(body.BodyOnInstance).OfType<HeldValues>().Where(found.Add))
            {
                pending.Push(next);
            }
        }
    }

    private Holdings RunSurely(Holdings before, Holdings after, Expression evaluated)
    {
        if(!IsOrdered || !isLive || isRunningOthers || IsAwaited(before) || IsAwaited(after) || IsUnsure(before))
        {
            return after;
        }

        var ran = new List<Holdings>();
        var functions = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var among = new List<Holdings>();

        foreach(var called in CalledMember.Of(evaluated, enclosing, DirectionOf, building.GetValueOrDefault(evaluated)))
        {
            if(called.Member is null && evaluated is InvocationExpression { Receiver: var receiver, Arguments: var given } && !IsOwnPlace(receiver))
            {
                if(FunctionsOf(before, receiver).Any(held => !IsKnown(held)))
                {
                    judge(before, Surely(before, receiver), given, RunAt.In(ambientAt.GetValueOrDefault(evaluated), [], here));
                }

                continue;
            }

            foreach(var (place, at) in KeptRunsAt(before, evaluated, called))
            {
                if(member is not Constructor)
                {
                    Record(place, at);
                }
                else if(place is WholeInstance)
                {
                    among.Add(at);
                }
                else if(AreFieldsSure)
                {
                    judge(at, IsUnsure(at) ? [] : HeldBy(at, SlotOf(SureIn(place))), [], null);
                }
            }
        }

        return ran.Exists(IsAwaited) ? Awaited : ran.Count == 0 ? after : Keep(after, ran, functions, among);

        void judge(Holdings at, IEnumerable<Held> sure, IReadOnlyList<Expression> given, RunAt? run)
        {
            var known = sure.Select(held => held.Source).OfType<Expression>().ToList();
            functions.UnionWith(known);
            ran.AddRange(known.Count == 0 ? [Holdings.Empty] : known.Select(function => Judged(at, function, given, run)));
        }
    }

    private Holdings Judged(Holdings at, object function, IReadOnlyList<Expression> given, RunAt? run, bool isSupposed = false)
    {
        var outer = (met, isSure, isRunningOthers);
        (met, isSure, isRunningOthers) = (null, true, isSupposed);
        var ran = Ran(at, function, InPlace, Given((Expression)function, given), run).State;
        (met, isSure, isRunningOthers) = outer;
        return ran;
    }

    private Holdings Keep(Holdings after, List<Holdings> ran, HashSet<object> functions, List<Holdings> among)
    {
        if(!writtenOnce.Any(name => left(ran, name).Count > 0))
        {
            return after;
        }

        ran = [.. ran, .. among.SelectMany(at => functions.Select(function => Judged(at, function, [], null, isSupposed: true)))];

        return ran.Exists(IsAwaited) ? Awaited : writtenOnce.Aggregate(after, (state, name) => left(ran, name) is { Count: > 0 } held ? state.SetItem(LeftIn(name), held) : state);

        ImmutableHashSet<Held> left(List<Holdings> states, object name)
        {
            return AreFieldsSure ? states.Select(state => IsUnsure(state) ? Held.Nothing : [.. Values(HeldBy(state, SureOf(name)))]).Aggregate((held, other) => held.Intersect(other)) : Held.Nothing;
        }
    }

    private Holdings WithoutLeft(Holdings state)
    {
        return lefts.Count == 0 ? state : state.RemoveRange(lefts.Values);
    }

    private IEnumerable<(string Place, Holdings At)> KeptRunsAt(Holdings state, Expression evaluated, CalledMember called)
    {
        return called.Member is null ? [(PlaceOf(((InvocationExpression)evaluated).Receiver), state)]
            : BodyOnInstance(called)?.KeptRuns.Select(ran => (ran.Place, Within(state, InContext(called, evaluated), ran.Before))) ?? [];
    }

    private void Record(string place, Holdings at)
    {
        if(member is Constructor || !isLive || isRunningOthers || IsAwaited(at) || ranKept.Count == RunsFollowed || (place is WholeInstance && ranKept.Count == 0))
        {
            return;
        }

        var seen = at.RemoveRange(at.Keys.Where(slot => slot is not FieldSlot && !ReferenceEquals(slot, HandedOver)));

        if(!ranKept.Exists(ran => ran.Place == place && Same(ran.State, seen)))
        {
            ranKept.Add((place, seen));
        }
    }

    private LeftSlot LeftIn(object named)
    {
        return lefts.TryGetValue(named, out var slot) ? slot : lefts[named] = new LeftSlot();
    }

    private sealed class LeftSlot() : LocalVariable("", ErrorType.Instance);
}
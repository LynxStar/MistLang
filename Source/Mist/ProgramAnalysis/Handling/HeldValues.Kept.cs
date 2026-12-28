using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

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
    private readonly List<(string Place, Holdings State, List<ImmutableArray<IMistType>> Contexts)> ranKept = [];
    private bool isCut;

    private IEnumerable<object> Nodes => roots.SelectMany(BodyWalker.DescendantsAndSelf);

    private bool IsBuiltInSight { get; }

    private bool AreFieldsSure => member is Constructor ? IsBuiltInSight && !MayFinishLater : !IsShifting;

    private bool MayFinishLater => IsShifting || HasAsyncCalls;

    private bool HasAsyncCalls { get; }

    private bool MayRunLater(object node)
    {
        return node is AsyncBlockExpression or AsyncExpression or LambdaExpression { IsAsync: true } or LocalFunctionStatement { Function.Modifiers.IsAsync: true }
            || CalledMember.Of(node, enclosing, DirectionOf, building.GetValueOrDefault(node))
                .Any(call => OnInstance(call) && Published(call)?.MayFinishLater == true);
    }

    private Holdings RunSurely(Evaluation scope, Holdings before, Holdings after, Expression evaluated)
    {
        if(!IsOrdered || !scope.IsLive || scope.IsRunningOthers || IsAwaited(before) || IsAwaited(after) || before.IsUnsure)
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
                if(FunctionsOf(scope, before, receiver).Any(held => !IsKnown(held)))
                {
                    judge(before, Surely(before, receiver), given, RunAt.In(ambientAt.GetValueOrDefault(evaluated), [], scope.Here));
                }

                continue;
            }

            foreach(var (place, at, contexts) in KeptRunsAt(scope, before, evaluated, called))
            {
                if(member is not Constructor)
                {
                    Record(scope, place, at, contexts);
                }
                else if(place is WholeInstance)
                {
                    among.Add(at);
                }
                else if(AreFieldsSure)
                {
                    judge(at, at.IsUnsure ? [] : HeldBy(at, SureIn(place)), [], null);
                }
            }
        }

        return ran.Exists(IsAwaited) ? Awaited : ran.Count == 0 ? after : Keep(scope, after, ran, functions, among);

        void judge(Holdings at, IEnumerable<Held> sure, IReadOnlyList<Expression> given, RunAt? run)
        {
            var known = sure.Select(held => held.Source).OfType<Expression>().ToList();
            functions.UnionWith(known);
            ran.AddRange(known.Count == 0 ? [Holdings.Empty] : known.Select(function => Judged(scope, at, function, given, run)));
        }
    }

    private Holdings Judged(Evaluation scope, Holdings at, object function, IReadOnlyList<Expression> given, RunAt? run, bool isSupposed = false)
    {
        scope = scope with { Met = null, IsSure = true, IsRunningOthers = isSupposed };
        return Ran(scope, at, function, InPlace, Given((Expression)function, given), run).State;
    }

    private Holdings Keep(Evaluation scope, Holdings after, List<Holdings> ran, HashSet<object> functions, List<Holdings> among)
    {
        if(!writtenOnce.Any(name => left(ran, name).Count > 0))
        {
            return after;
        }

        ran = [.. ran, .. among.SelectMany(at => functions.Select(function => Judged(scope, at, function, [], null, isSupposed: true)))];

        return ran.Exists(IsAwaited) ? Awaited : writtenOnce.Aggregate(after, (state, name) => left(ran, name) is { Count: > 0 } held ? state.SetItem(new LeftSlot(name), held) : state);

        ImmutableHashSet<Held> left(List<Holdings> states, object name)
        {
            return AreFieldsSure ? states.Select(state => state.IsUnsure ? Held.Nothing : [.. Values(HeldBy(state, new SureSlot(name)))]).Aggregate((held, other) => held.Intersect(other)) : Held.Nothing;
        }
    }

    private static Holdings WithoutLeft(Holdings state)
    {
        return state.RemoveRange(state.Slots.Keys.OfType<LeftSlot>());
    }

    private IEnumerable<(string Place, Holdings At, IEnumerable<ImmutableArray<IMistType>> Contexts)> KeptRunsAt(
        Evaluation scope, Holdings state, Expression evaluated, CalledMember called)
    {
        var ambient = ambientAt.GetValueOrDefault(evaluated);

        if(called.Member is null)
        {
            yield return (PlaceOf(((InvocationExpression)evaluated).Receiver), state, [offered([])]);
            yield break;
        }

        foreach(var ran in EffectsOnInstance(called)?.Stored ?? [])
        {
            var before = Within(scope, state, InContext(scope, called, evaluated), ran.Before);
            yield return (ran.Place, before, ran.Contexts.Select(offered));
        }

        ImmutableArray<IMistType> offered(ImmutableArray<IMistType> under)
        {
            return [.. RunAt.In(ambient, [.. under.Select(key => called.Closing.Apply(key, interner: null))], scope.Here).Offered()];
        }
    }

    private void Record(Evaluation scope, string place, Holdings at, IEnumerable<ImmutableArray<IMistType>>? contexts = null)
    {
        if(member is Constructor || !scope.IsLive || scope.IsRunningOthers || IsAwaited(at) || ranKept.Count == RunsFollowed || (place is WholeInstance && ranKept.Count == 0))
        {
            return;
        }

        var seen = at.RemoveRange(at.Slots.Keys.Where(slot => slot is not InstancePart && !ReferenceEquals(slot, HandedOver)));

        var index = ranKept.FindIndex(ran => ran.Place == place && Same(ran.State, seen));
        if(index < 0)
        {
            index = ranKept.Count;
            ranKept.Add((place, seen, []));
        }

        var known = ranKept[index].Contexts;
        foreach(var offered in contexts ?? [])
        {
            if(known.Count < RunsFollowed && !known.Exists(keys => CallbackContext.Same(keys, offered)))
            {
                known.Add(offered);
            }
        }
    }

    private sealed record LeftSlot(object Named);
}
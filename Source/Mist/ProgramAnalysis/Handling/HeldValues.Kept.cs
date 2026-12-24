using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// Which functions the fields of an object under construction hold, and where its constructor runs them. They are followed as
/// a second place beside the field, so whatever ends what is known of the field ends this too. A run found here only adds to
/// what the function is judged by. What it leaves in the fields still counts as something that may have happened, and it is
/// followed only while nothing outside the constructor can have put another function there and nothing it calls can finish
/// after it returned.
/// </summary>
internal sealed partial class HeldValues
{
    private const string OfFunctions = "()";

    private readonly bool isBuiltInSight;
    private readonly object member;
    private readonly IReadOnlyList<object> roots;
    private readonly List<(string Place, Holdings State)> ranKept = [];
    private bool? mayFinishLater;

    private IEnumerable<object> Nodes => roots.SelectMany(BodyWalker.DescendantsAndSelf);

    private IEnumerable<(string Place, Leaving Before)> KeptRuns => ranKept.Select(ran => (ran.Place, LeavingAt(ran.State)));

    private bool MayFinishLater => mayFinishLater ??= OnInstance().Any(body => body.IsAsync);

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

    private static string FunctionsIn(string place)
    {
        return place + OfFunctions;
    }

    private static bool IsOfFunctions(string place)
    {
        return place.EndsWith(OfFunctions, StringComparison.Ordinal);
    }

    private static bool IsOfFunctions(LocalVariable local)
    {
        return local is FieldSlot && IsOfFunctions(local.Name);
    }

    private Holdings KeepFunctions(Holdings before, AssignmentExpression assignment, Holdings after)
    {
        return IsOrdered && !assignment.IsCoalescing && assignment.Target.Type is IFunctionType && IsOwnPlace(assignment.Target)
            ? after.SetItem(SlotOf(FunctionsIn(PlaceOf(assignment.Target))), [.. KnownFunctions(before, assignment.Value)]) : after;
    }

    private IEnumerable<Held> KnownFunctions(Holdings state, Expression value)
    {
        return Operands.Selected(value).SelectMany(selected => IsOwnPlace(selected) ? HeldBy(state, SlotOf(FunctionsIn(PlaceOf(selected)))) : FunctionsOf(state, selected).Where(IsKnown));
    }

    private IEnumerable<Held> MovedFunctions(Holdings state, CalledMember called, Held held)
    {
        return called.Member is null || called.LocalFunction is not null ? [held]
            : called.Arguments.Where(argument => ReferenceEquals(argument.Parameter, held.Source)).SelectMany(argument => KnownFunctions(state, argument.Value));
    }

    private Holdings RunKept(Holdings after, Holdings state, Expression evaluated, CalledMember called)
    {
        if(!isLive || isRunningOthers || IsAwaited(state))
        {
            return after;
        }

        IReadOnlyList<(string Place, Holdings At)> runs = evaluated is InvocationExpression { Method: null, Receiver: var receiver } ? IsOwnPlace(receiver) ? [(FunctionsIn(PlaceOf(receiver)), state)] : []
            : BodyOnInstance(called)?.KeptRuns.Select(ran => (ran.Place, Within(state, called, ran.Before))).ToList() ?? [];

        foreach(var (place, at) in runs)
        {
            if(!isBuiltInSight)
            {
                Record(place, at);
            }
            else if(!MayFinishLater)
            {
                after = RunKept(after, place, at);
            }
        }

        return after;
    }

    private Holdings RunKept(Holdings after, string place, Holdings at)
    {
        var outer = met;
        met = null;

        foreach(var held in IsAwaited(at) ? [] : HeldBy(at, SlotOf(place)))
        {
            var function = held.Source is FunctionReferenceExpression group ? CalledMember.ClosedAt(group, null).First().LocalFunction : held.Source;

            if(function is not null && written.ContainsKey(function))
            {
                after = WithLocals(after, WithoutRenewed(Within(at, function, InPlace, Seen(WithoutRenewed(at)), run: null, isKept: true).State));
            }
        }

        met = outer;
        return after;
    }

    private void Record(string place, Holdings at)
    {
        var seen = at.RemoveRange(at.Keys.Where(slot => slot is not FieldSlot && !ReferenceEquals(slot, HandedOver)));

        if(ranKept.Count < RunsFollowed && !ranKept.Exists(ran => ran.Place == place && Same(ran.State, seen)))
        {
            ranKept.Add((place, seen));
            grew = true;
        }
    }
}
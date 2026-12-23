using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a lambda, a local function or a method group leaves in the instance's fields and takes from context, counted where it
/// runs and not where it is written. One kept where it is not followed, in a field, an array or other code, may run at any
/// later call or not at all, so a field then holds only what it holds either way: refusing on what the function might have
/// linked would refuse a program that never runs it.
/// </summary>
internal sealed partial class HeldValues
{
    private const int RunsFollowed = 64;

    private static readonly CalledMember InPlace = new(null, "", TypeSubstitution.Empty, []);
    private static readonly LocalVariable HandedOver = new("", ErrorType.Instance);
    private static readonly object OthersRan = new();
    private static readonly IReadOnlyList<IMistType>[] Outside = [[]];

    private readonly Dictionary<object, FlowGraph> written = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<RunAt>> ranAt = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, FunctionSlot> functions = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> followed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> renamed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, HandedFunction> handedOver = new(ReferenceEqualityComparer.Instance);
    private RunAt? here;
    private bool isLive;
    private bool isRunningOthers;

    public IEnumerable<IReadOnlyList<IMistType>> RunsOf(object function)
    {
        return ranAt.GetValueOrDefault(function, []).Select(run => run.Offered().ToList());
    }

    private Holdings Name(Holdings state, LocalVariable local, Expression value, bool mayKeep = false)
    {
        if(!IsOrdered)
        {
            return state;
        }

        var named = FunctionsOf(state, value).ToList();
        var slot = SlotOf(local);

        if(!ReferenceEquals(declaredIn.GetValueOrDefault(local, outermost!), running))
        {
            grew |= renamed.Add(local);
        }

        if(renamed.Contains(local))
        {
            state = HandOn(state, named);
        }

        return !state.ContainsKey(slot) && !named.Any(IsKnown) ? state : state.SetItem(slot, [.. mayKeep ? named.Concat(HeldBy(state, slot)) : named]);
    }

    private Holdings NameTarget(Holdings state, AssignmentExpression assignment, Expression target, Expression value)
    {
        return target is LocalReferenceExpression { Local: { IsRef: false } local } ? Name(state, local, value, assignment.IsCoalescing) : state;
    }

    private Holdings RunFunctions(Holdings state, Expression evaluated)
    {
        if(!IsOrdered)
        {
            return state;
        }

        var at = ambientAt.GetValueOrDefault(evaluated);
        var run = RunAt.In(at, [], here);

        foreach(var called in CallsAt(evaluated))
        {
            foreach(var (function, under) in RunBy(state, called))
            {
                _ = Ran(state, function, InPlace, [], RunAt.In(at, under, here));
            }

            state = called.LocalFunction is { } local ? Ran(state, local, called, called.Arguments.Where(argument => argument.Parameter is not null).Select(argument => (argument.Parameter!, argument.Value)), run)
                : called.Member is null && evaluated is InvocationExpression invoked ? Run(state, invoked, run)
                : state;
        }

        return state;
    }

    private Holdings Run(Holdings state, InvocationExpression invoked, RunAt run)
    {
        var known = FunctionsOf(state, invoked.Receiver).ToList();
        var ran = known.Select(held => held.Source is Expression function ? Ran(state, function, InPlace, Given(function, invoked.Arguments), run) : RanElsewhere(state, held.Source, run)).ToList();

        return known.Exists(held => ReferenceEquals(held.Source, Held.Anything)) ? ran.Aggregate(Either) : ran.Aggregate(Join);
    }

    private static IEnumerable<(object Parameter, Expression Value)> Given(Expression function, IReadOnlyList<Expression> arguments)
    {
        return function switch
        {
            LambdaExpression lambda => lambda.Parameters.Select(Named).Zip(arguments),
            FunctionReferenceExpression group => (group.Method.SourceDeclaration ?? group.Method).ParametersList.Zip(arguments).Select(pair => ((object)pair.First, pair.Second)),
            _ => [],
        };
    }

    private IEnumerable<(object Function, IReadOnlyList<IMistType> Under)> RunBy(Holdings state, CalledMember called)
    {
        foreach(var argument in called.LocalFunction is null && called.Member is not null ? called.Arguments : [])
        {
            var handed = FunctionsOf(state, argument.Value).Where(held => !ReferenceEquals(held.Source, Held.Anything)).ToList();

            if(handed.Count == 0 || argument.Parameter is null)
            {
                continue;
            }

            var runs = called.RunsAtOnce(argument) ? Outside : bodyOf!(called)?.RunsOf(argument.Parameter) ?? [];

            foreach(var under in runs)
            {
                foreach(var function in handed)
                {
                    yield return (function.Source, [.. under.Select(key => called.Closing.Apply(key, interner: null))]);
                }
            }
        }
    }

    private Holdings RanElsewhere(Holdings state, object function, RunAt run)
    {
        if(function is Parameter)
        {
            _ = IsRecorded(function, run);
        }

        return MayRun(state);
    }

    private bool IsRecorded(object function, RunAt run)
    {
        if(!isLive)
        {
            return false;
        }

        var known = ranAt.TryGetValue(function, out var runs) ? runs : ranAt[function] = [];

        if(known.Count == RunsFollowed)
        {
            return known.Contains(run);
        }

        grew |= known.Add(run);
        return true;
    }

    private Holdings RunAsync(Holdings state, AsyncBlockExpression block)
    {
        return Either(state, Within(state, block, InPlace, Seen(state), here));
    }

    private Holdings RunImplied(Holdings state, CalledMember called)
    {
        return RunOthers(Move(state, called), called);
    }

    private Holdings RunOthers(Holdings state, CalledMember called)
    {
        if(!IsOrdered || called is { Member: null or PropertyAccessor { IsAuto: true } } or { LocalFunction: not null })
        {
            return state;
        }

        return BodyOnInstance(called) is { } body ? After(state, body) : MayRun(state);
    }

    private Holdings After(Holdings state, HeldValues body)
    {
        state = body.LetGo.Any(held => !ReferenceEquals(held.Source, OthersRan)) ? LetGoOf(state, [new Held(Held.Anything)]) : state;

        return body.LetGo.Contains(new Held(OthersRan)) ? MayRun(state) : state;
    }

    private Holdings HandOn(Holdings state, IEnumerable<Held> handed)
    {
        var bare = WithoutFields(state);
        var ran = handed.Where(held => IsKnown(held) && held.Source is Expression).Select(held => (Held: held, After: Ran(bare, held.Source, InPlace, [], run: null))).ToList();

        return ran.Exists(function => IsAwaited(function.After)) ? Awaited
            : LetGoOf(state, ran.Where(function => function.After.Keys.OfType<FieldSlot>().Any()).Select(function => function.Held));
    }

    private Holdings LetGoOf(Holdings state, IEnumerable<Held> handed)
    {
        var known = HeldBy(state, HandedOver);
        var joined = known.Union(handed);
        return joined.Count == known.Count ? state : state.SetItem(HandedOver, joined);
    }

    private Holdings MayRun(Holdings state)
    {
        state = LetGoOf(state, [new Held(OthersRan)]);

        if(isRunningOthers)
        {
            return state;
        }

        isRunningOthers = true;
        var seen = Known(Seen(state));

        foreach(var held in HeldBy(state, HandedOver))
        {
            state = held.Source is Expression function ? MayLeave(state, function, seen)
                : ReferenceEquals(held.Source, Held.Anything) ? state.SetItems(state.Keys.OfType<FieldSlot>().Select(slot => KeyValuePair.Create((LocalVariable)slot, Held.Nothing)))
                : state;
        }

        isRunningOthers = false;
        return state;
    }

    private Holdings MayLeave(Holdings state, Expression function, Holdings seen)
    {
        if(!handedOver.TryGetValue(function, out var handed))
        {
            handed = handedOver[function] = Handed(function);
        }

        if(IsAwaited(state) || (handed.Left is null && !written.ContainsKey(handed.Function)))
        {
            return state;
        }

        if((handed.Left ?? LeftBy(new FunctionRun(handed.Function, IsLive: false, IsRunningOthers: true, null), seen)) is not { } left)
        {
            return Awaited;
        }

        var narrowed = state;

        foreach(var (place, moved) in left.Moves)
        {
            var slot = SlotOf(place);
            var known = HeldBy(state, slot);
            var kept = known.IsEmpty ? known : known.Intersect(moved.SelectMany(held => Moved(state, handed.Called, held)));
            narrowed = kept.Count == known.Count && state.ContainsKey(slot) ? narrowed : narrowed.SetItem(slot, kept);
        }

        return LetGoOf(narrowed, left.LetGo);
    }

    private HandedFunction Handed(Expression function)
    {
        if(function is not FunctionReferenceExpression group)
        {
            return new HandedFunction(function, InPlace, null);
        }

        if(CalledMember.ClosedAt(group, null).First() is { LocalFunction: { } local } named)
        {
            return new HandedFunction(local, named, null);
        }

        var left = ImpliedCalls(group).FirstOrDefault() is { } called ? RunImplied(Holdings.Empty, called with { Context = [] }) : MayRun(Holdings.Empty);

        return new HandedFunction(function, InPlace, new Leaving(left.Keys.OfType<FieldSlot>().ToDictionary(slot => slot.Name, slot => HeldBy(left, slot)), HeldBy(left, HandedOver)));
    }

    private Holdings Either(Holdings state, Holdings ran)
    {
        if(IsAwaited(state) || IsAwaited(ran))
        {
            return Awaited;
        }

        return ran.Keys.Where(slot => slot is FieldSlot || ReferenceEquals(slot, HandedOver)).Aggregate(state, (kept, slot) => kept.SetItem(slot, slot is FieldSlot
            ? HeldBy(kept, slot).Intersect(HeldBy(ran, slot)) : HeldBy(kept, slot).Union(HeldBy(ran, slot))));
    }

    /// <summary>
    /// The state after <paramref name="function"/> ran. Where no <paramref name="run"/> of it is known, only what it would leave
    /// is wanted, and what it takes from context counts for nothing.
    /// </summary>
    private Holdings Ran(Holdings state, object function, CalledMember called, IEnumerable<(object Parameter, Expression Value)> given, RunAt? run)
    {
        if(function is Parameter && run is not null)
        {
            return RanElsewhere(state, function, run);
        }

        if(run is not null && !IsRecorded(function, run))
        {
            run = null;
        }

        if(function is FunctionReferenceExpression group)
        {
            if(CalledMember.ClosedAt(group, null).First() is { LocalFunction: { } local } named)
            {
                return Ran(state, local, run is null ? named : InContext(named, key => Offering(run, key)), given, run);
            }

            var implied = ImpliedCalls(group).Select(member => run is null ? member with { Context = [] } : InContext(member, key => Offering(run, key))).ToList();

            return implied.Count == 0 ? MayRun(state) : implied.Aggregate(state, RunImplied);
        }

        var entry = given.Aggregate(Seen(state), (current, argument) => current.SetItem(SlotOf(argument.Parameter), [.. FunctionsOf(state, argument.Value)]));

        return Within(state, function, called, entry, run);
    }

    private static Holdings WithoutFields(Holdings state)
    {
        var bare = state.RemoveRange(state.Keys.OfType<FieldSlot>());

        return bare.TryGetValue(HandedOver, out var handed) ? bare.SetItem(HandedOver, handed.Remove(new Held(OthersRan))) : bare;
    }

    private IEnumerable<Held> FunctionsOf(Holdings state, Expression value)
    {
        return Operands.Selected(value).SelectMany(function => function switch
        {
            FunctionReferenceExpression or LambdaExpression => [new Held(function)],
            LocalReferenceExpression { Local: { IsRef: false } local } when !renamed.Contains(local) => HeldBy(state, SlotOf(local)),
            _ => (IEnumerable<Held>)[new Held(Held.Anything)],
        });
    }

    private static bool IsKnown(Held held)
    {
        return !ReferenceEquals(held.Source, Held.Anything);
    }

    private static object Named(LocalVariable local)
    {
        return (object?)local.Parameter ?? local;
    }

    private FunctionSlot SlotOf(LocalVariable local)
    {
        return SlotOf(Named(local));
    }

    private FunctionSlot SlotOf(object named)
    {
        return functions.TryGetValue(named, out var slot) ? slot : functions[named] = new FunctionSlot(named);
    }

    private sealed record HandedFunction(object Function, CalledMember Called, Leaving? Left);

    private sealed class FunctionSlot(object named) : LocalVariable("", ErrorType.Instance)
    {
        public object Named { get; } = named;
    }
}
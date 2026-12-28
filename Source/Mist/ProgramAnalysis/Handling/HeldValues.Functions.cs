using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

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
    private static readonly object HandedOver = new();
    private static readonly object OthersRan = new();

    private readonly Dictionary<object, FlowGraph> written = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<RunAt>> ranAt = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Parameter, List<(RunAt Run, Holdings State)>> ranIn = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Expression> followed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LocalVariable> renamed = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, HandedFunction> handedOver = new(ReferenceEqualityComparer.Instance);

    private Holdings Name(Evaluation scope, Holdings state, LocalVariable local, Expression value, bool mayKeep = false)
    {
        if(!IsOrdered)
        {
            return state;
        }

        var named = FunctionsOf(scope, state, value).ToList();
        var slot = new FunctionSlot(Named(local));

        if(!ReferenceEquals(declaredIn.GetValueOrDefault(local, outermost!), scope.Graph))
        {
            grew |= renamed.Add(local);
        }

        if(renamed.Contains(local))
        {
            state = HandOn(scope, state, named);
        }

        return !state.Slots.ContainsKey(slot) && !named.Any(IsKnown) ? state : state.SetItem(slot, [.. mayKeep ? named.Concat(HeldBy(state, slot)) : named]);
    }

    private Holdings NameTarget(Evaluation scope, Holdings state, AssignmentExpression assignment, Expression target, Expression value)
    {
        return target is LocalReferenceExpression { Local: { IsRef: false } local } ? Name(scope, state, local, value, assignment.IsCoalescing) : state;
    }

    /// <summary>
    /// The runs a callee makes of the functions it is handed, each from what the fields hold where the callee makes it. Other
    /// functions may run around it, so only the locals it writes are taken from here: <see cref="MayRun"/> counts its fields.
    /// </summary>
    private Holdings RunHanded(Evaluation scope, Holdings state, Expression evaluated)
    {
        var after = state;
        scope = scope with { IsHanded = true };

        foreach(var called in IsOrdered ? CallsAt(scope, evaluated) : [])
        {
            foreach(var (function, under, before) in RunBy(scope, state, called))
            {
                after = WithLocals(scope, after, Ran(scope, before, function, InPlace, [], RunAt.In(ambientAt.GetValueOrDefault(evaluated), under, scope.Here)).State);
            }
        }

        return after;
    }

    private Holdings RunFunctions(Evaluation scope, Holdings state, Expression evaluated)
    {
        if(!IsOrdered || evaluated is not InvocationExpression invoked)
        {
            return state;
        }

        var run = RunAt.In(ambientAt.GetValueOrDefault(evaluated), [], scope.Here);

        foreach(var called in CallsAt(scope, evaluated))
        {
            var ran = called.LocalFunction is { } local ? Ran(scope, state, local, called, called.Arguments.Where(argument => argument.Parameter is not null).Select(argument => (argument.Parameter!, argument.Value)), run)
                : called.Member is null ? Run(scope, state, invoked, run)
                : new Outcome(state, null);

            if(ran.Returned is { } returned && !IsAwaited(ran.State))
            {
                Read(scope, evaluated, returned);
            }

            state = ran.State;
        }

        return state;
    }

    private Outcome Run(Evaluation scope, Holdings state, InvocationExpression invoked, RunAt run)
    {
        var known = FunctionsOf(scope, state, invoked.Receiver).ToList();
        var ran = known.Select(held => held.Source is Expression function ? Ran(scope, state, function, InPlace, Given(function, invoked.Arguments), run) : RanElsewhere(scope, state, held.Source, run)).ToList();
        var after = ran.Select(outcome => outcome.State);

        return new Outcome(known.Exists(held => !IsKnown(held)) ? after.Aggregate((left, right) => Either(scope, left, right)) : after.Aggregate(Join),
            ran.TrueForAll(outcome => outcome.Returned is not null) ? ran.Aggregate(Union(scope, invoked.Arguments), (held, outcome) => held.Union(outcome.Returned!)) : null);
    }

    private static IEnumerable<(object Parameter, Expression Value)> Given(Expression function, IReadOnlyList<Expression> arguments)
    {
        return function switch
        {
            LambdaExpression lambda => ArgumentInput.Supplied(lambda.Parameters.Select(Named), arguments),
            FunctionReferenceExpression group => ArgumentInput.Supplied<object>((group.Method.SourceDeclaration ?? group.Method).ParametersList, arguments),
            _ => [],
        };
    }

    private IEnumerable<(object Function, IReadOnlyList<IMistType> Under, Holdings Before)> RunBy(Evaluation scope, Holdings state, CalledMember called)
    {
        foreach(var argument in called.LocalFunction is null && called.Member is not null ? called.Arguments : [])
        {
            var handed = FunctionsOf(scope, state, argument.Value).Where(held => !ReferenceEquals(held.Source, Held.Anything)).ToList();

            if(handed.Count == 0 || argument.Parameter is null)
            {
                continue;
            }

            foreach(var (under, before) in RunsOf(called, argument))
            {
                runWhereHanded.UnionWith(Operands.Selected(argument.Value));

                foreach(var function in handed)
                {
                    yield return (function.Source, [.. under.Select(key => called.Closing.Apply(key, interner: null))], before is null ? state : Within(scope, state, called, before));
                }
            }
        }
    }

    private IEnumerable<(ImmutableArray<IMistType> Under, EffectSnapshot? Before)> RunsOf(CalledMember called, HandedArgument argument)
    {
        if(called.RunsAtOnce(argument))
        {
            yield return ([], null);
            yield break;
        }

        foreach(var run in effectsOf!(called)?.Parameters ?? [])
        {
            if(ReferenceEquals(run.Parameter, argument.Parameter))
            {
                yield return (run.Under, run.Before);
            }
        }
    }

    private Holdings Within(Evaluation scope, Holdings state, CalledMember called, EffectSnapshot before)
    {
        return After(scope, IsOnOwnInstance(called) ? Moved(scope, state, before.Moves, called) : state, before);
    }

    private Outcome RanElsewhere(Evaluation scope, Holdings state, object function, RunAt run)
    {
        if(function is Parameter parameter && !scope.IsSure && IsRecorded(scope, function, run))
        {
            var known = ranIn.TryGetValue(parameter, out var runs) ? runs : ranIn[parameter] = [];
            var seen = state.RemoveRange(state.Slots.Keys.Where(slot => slot is not InstancePart && !ReferenceEquals(slot, HandedOver)));

            var alike = known.FindIndex(ran => ran.Run.Equals(run) && Same(Bare(ran.State), Bare(seen)));

            if(alike >= 0)
            {
                if(!known[alike].State.IsUnsure && !Same(known[alike].State, seen))
                {
                    known[alike] = (run, MadeUnsure(Bare(seen)));
                    grew = true;
                }
            }
            else if(known.Count < RunsFollowed)
            {
                known.Add((run, seen));
                grew = true;
            }
        }

        Meet(scope, state);
        Record(scope, WholeInstance, state);
        return new Outcome(MayRun(scope, state), null);
    }

    private bool IsRecorded(Evaluation scope, object function, RunAt run)
    {
        if(!scope.IsLive)
        {
            return false;
        }

        var ran = scope.IsSure ? ranSurely : ranAt;
        var known = ran.TryGetValue(function, out var runs) ? runs : ran[function] = [];

        if(known.Count == RunsFollowed)
        {
            return known.Contains(run);
        }

        grew |= known.Add(run) && !scope.IsSure;
        return true;
    }

    private Holdings RunAsync(Evaluation scope, Holdings state, AsyncBlockExpression block)
    {
        var ran = Within(scope, state, block, InPlace, Seen(scope, state), scope.Here);

        if(ran.Returned is { } returned && !IsAwaited(ran.State))
        {
            Read(scope, block, returned);
        }

        return Either(scope, state, ran.State);
    }

    private Holdings RunImplied(Evaluation scope, Holdings state, CalledMember called)
    {
        return RunOthers(scope, Move(scope, state, called), called);
    }

    private Holdings RunOthers(Evaluation scope, Holdings state, CalledMember called)
    {
        if(!IsOrdered || called is { Member: null or PropertyAccessor { IsAuto: true } } or { LocalFunction: not null })
        {
            return state;
        }

        if(EffectsOnInstance(called) is { } effects)
        {
            return After(scope, state, effects.Exit);
        }

        Meet(scope, state);
        Record(scope, WholeInstance, state);
        var replaces = MayReplace(called);
        isCut |= replaces;
        return MayRun(scope, replaces ? MadeUnsure(state) : state);
    }

    private Holdings After(Evaluation scope, Holdings state, EffectSnapshot? snapshot)
    {
        state = snapshot is { HandsOn: true } ? LetGoOf(state, [new Held(Held.Anything)]) : state;

        return snapshot is { MayRunOthers: true } ? MayRun(scope, state) : state;
    }

    private Holdings HandOn(Evaluation scope, Holdings state, IEnumerable<Held> handed)
    {
        var bare = WithoutFields(state);
        scope = scope with { IsRunningOthers = true };
        var ran = handed.Where(held => IsKnown(held) && held.Source is Expression).Select(held => (Held: held, After: Ran(scope, bare, held.Source, InPlace, [], run: null).State)).ToList();

        return ran.Exists(function => IsAwaited(function.After)) ? Awaited
            : LetGoOf(state, ran.Where(function => function.After.IsUnsure || function.After.Slots.Keys.OfType<InstancePart>().Any()).Select(function => function.Held));
    }

    private Holdings LetGoOf(Holdings state, IEnumerable<Held> handed)
    {
        var known = HeldBy(state, HandedOver);
        var joined = known.Union(handed);
        return joined.Count == known.Count ? state : state.SetItem(HandedOver, joined);
    }

    private Holdings MayRun(Evaluation scope, Holdings state)
    {
        state = LetGoOf(WithoutLeft(state), [new Held(OthersRan)]);

        if(scope.IsRunningOthers)
        {
            return state;
        }

        scope = scope with { IsRunningOthers = true };
        var seen = Known(Seen(scope, WithoutFields(state)));
        Holdings before;

        do
        {
            before = state;

            foreach(var held in HeldBy(state, HandedOver))
            {
                state = held.Source is Expression function ? MayLeave(scope, state, function, seen)
                    : ReferenceEquals(held.Source, Held.Anything) ? state.SetItems(state.Slots.Keys.OfType<InstancePart>().Select(slot => KeyValuePair.Create((object)slot, Held.Nothing)))
                    : state;
            }
        }
        while(!IsAwaited(state) && !Same(before, state));

        return state;
    }

    private Holdings MayLeave(Evaluation scope, Holdings state, Expression function, Holdings seen)
    {
        if(!handedOver.TryGetValue(function, out var handed))
        {
            handed = handedOver[function] = Handed(scope, function);
        }

        if(IsAwaited(state) || (handed.Left is null && !written.ContainsKey(handed.Function)))
        {
            return state;
        }

        if((handed.Left ?? LeftFrom(scope, new FunctionRun(handed.Function, IsLive: false, IsRunningOthers: true, null), seen)) is not { } left)
        {
            return Awaited;
        }

        var narrowed = left.Moves.IsUnsure ? MadeUnsure(state) : state;

        foreach(var (slot, moved) in left.Moves.Replacements)
        {
            var known = HeldBy(state, slot);
            var kept = known.IsEmpty ? known : known.Intersect(moved.SelectMany(held => Moved(scope, state, handed.Called, slot, held)));
            narrowed = kept.Count == known.Count && state.Slots.ContainsKey(slot) ? narrowed : narrowed.SetItem(slot, kept);
        }

        return LetGoOf(narrowed, left.LetGo);
    }

    private HandedFunction Handed(Evaluation scope, Expression function)
    {
        if(function is not FunctionReferenceExpression group)
        {
            return new HandedFunction(function, InPlace, null);
        }

        if(CalledMember.ClosedAt(group, null).First() is { LocalFunction: { } local } named)
        {
            return new HandedFunction(local, named, null);
        }

        var left = ImpliedCalls(scope, group).FirstOrDefault() is { } called ? RunImplied(scope, Holdings.Empty, called with { Context = [] }) : MayRun(scope, Holdings.Empty);

        return new HandedFunction(function, InPlace, LeavingAt(left, includeShared: false));
    }

    private Holdings Either(Evaluation scope, Holdings state, Holdings ran)
    {
        if(IsAwaited(state) || IsAwaited(ran))
        {
            return Awaited;
        }

        return ran.Slots.Keys.Where(slot => slot is InstancePart || ReferenceEquals(slot, HandedOver)).Aggregate(WithLocals(scope, ran.IsUnsure ? MadeUnsure(state) : state, ran), (kept, slot) => kept.SetItem(slot, slot is InstancePart
            ? HeldBy(kept, slot).Intersect(HeldBy(ran, slot)) : HeldBy(kept, slot).Union(HeldBy(ran, slot))));
    }

    private Holdings WithLocals(Evaluation scope, Holdings state, Holdings ran)
    {
        return IsAwaited(state) || IsAwaited(ran) ? Awaited
            : ran.Slots.Where(entry => entry.Key is LocalVariable && !entry.Value.IsSubsetOf(HeldBy(state, entry.Key))).Aggregate(state, (current, entry) => Set(scope, current, (LocalVariable)entry.Key, entry.Value, mayKeep: true));
    }

    /// <summary>
    /// The state after <paramref name="function"/> ran. Where no <paramref name="run"/> of it is known, only what it would leave
    /// is wanted, and what it takes from context counts for nothing.
    /// </summary>
    private Outcome Ran(Evaluation scope, Holdings state, object function, CalledMember called, IEnumerable<(object Parameter, Expression Value)> given, RunAt? run)
    {
        if(function is Parameter && run is not null)
        {
            return RanElsewhere(scope, state, function, run);
        }

        run = run is not null && scope.IsSure ? Settled(scope, run) : run;

        if(run is not null && !IsRecorded(scope, function, run))
        {
            run = null;
        }

        if(function is FunctionReferenceExpression group)
        {
            if(CalledMember.ClosedAt(group, null).First() is { LocalFunction: { } local } named)
            {
                return Ran(scope, state, local, run is null ? named : InContext(named, key => Offering(scope, run, key)), given, run);
            }

            var implied = ImpliedCalls(scope, group).Select(member => run is null ? member with { Context = [] } : InContext(member, key => Offering(scope, run, key))).ToList();

            return new Outcome(implied.Count == 0 ? MayRun(scope, state) : implied.Aggregate(state, (before, target) => RunImplied(scope, before, target)), null);
        }

        var entry = given.Aggregate(Seen(scope, state), (current, argument) => current.SetItem(new FunctionSlot(argument.Parameter), [.. FunctionsOf(scope, state, argument.Value)])
            .SetItem(new SureSlot(argument.Parameter), argument.Value.Type is IFunctionType ? [.. Surely(state, argument.Value)] : HeldBy(Holdings.Empty, new SureSlot(argument.Parameter))));

        return Within(scope, state, function, called, entry, run);
    }

    private static Holdings WithoutFields(Holdings state)
    {
        var bare = Bare(state.RemoveRange(state.Slots.Keys.OfType<InstancePart>()));

        return bare.Slots.TryGetValue(HandedOver, out var handed) ? bare.SetItem(HandedOver, handed.Remove(new Held(OthersRan))) : bare;
    }

    private IEnumerable<Held> FunctionsOf(Evaluation scope, Holdings state, Expression value)
    {
        return Operands.Selected(value).SelectMany(function => function switch
        {
            FunctionReferenceExpression or LambdaExpression => [new Held(function)],
            LocalReferenceExpression when scope.IsSure && !scope.IsRunningOthers => SureFunctions(state, function),
            LocalReferenceExpression { Local: { IsRef: false } local } when !renamed.Contains(local) => HeldBy(state, new FunctionSlot(Named(local))),
            _ => [new Held(Held.Anything)],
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

    private static object NameOf(object slot)
    {
        return slot switch
        {
            FunctionSlot function => function.Named,
            SureSlot sure => sure.Named,
            LocalVariable local => Named(local),
            _ => slot,
        };
    }

    private sealed record FunctionSlot(object Named);

    private readonly record struct Outcome(Holdings State, ImmutableHashSet<Held>? Returned);

    private sealed record HandedFunction(object Function, CalledMember Called, Leaving? Left);
}
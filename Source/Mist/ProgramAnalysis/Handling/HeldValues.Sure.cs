using Mist.ProgramAnalysis.Content;
using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Holdings = System.Collections.Immutable.ImmutableDictionary<Mist.ProgramModel.Model.LocalVariable, System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.Handling.Held>>;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a place holds for certain on some path: a function or a value that only plain copies brought there. It is followed beside
/// what the place may hold, and only a function the pass could not follow before is judged by it, so it can add a refusal and never
/// take one away. What came out of a call, was written in part, or was left by a member or a function that is not solved exactly is
/// not sure, and where that cannot be told place by place the whole state is <see cref="Unsure"/> from there on.
/// </summary>
internal sealed partial class HeldValues
{
    private const char OfSure = '!';
    private const string Unsure = "?!";

    private readonly Dictionary<object, SureSlot> sures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, bool> replacing = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<RunAt>> ranSurely = new(ReferenceEqualityComparer.Instance);
    private bool isSure;
    private bool isApart;

    private static string SureIn(string place)
    {
        return place + OfSure;
    }

    private static bool IsSurePlace(string place)
    {
        return place.EndsWith(OfSure);
    }

    private static bool IsBeside(LocalVariable local)
    {
        return local is SureSlot or LeftSlot || (local is FieldSlot && IsSurePlace(local.Name));
    }

    private static Holdings Bare(Holdings state)
    {
        return state.RemoveRange(state.Keys.Where(IsBeside));
    }

    private Holdings MadeUnsure(Holdings state)
    {
        return state.SetItem(SlotOf(Unsure), [new Held(Held.Anything)]);
    }

    private bool IsUnsure(Holdings state)
    {
        return state.TryGetValue(SlotOf(Unsure), out var held) && !held.SetEquals(HeldBy(Holdings.Empty, SlotOf(Unsure)));
    }

    private IEnumerable<Held> Surely(Holdings state, Expression value)
    {
        return IsUnsure(state) ? [] : Operands.Selected(value).SelectMany(selected => selected switch
        {
            FunctionReferenceExpression or LambdaExpression => [new Held(selected)],
            LocalReferenceExpression { Local: { IsRef: false } local } => SureBy(state, local),
            _ when IsOwnPlace(selected) => HeldBy(state, SlotOf(SureIn(PlaceOf(selected)))),
            _ => (IEnumerable<Held>)[],
        });
    }

    private IEnumerable<Held> SureFunctions(Holdings state, Expression value)
    {
        var sure = Surely(state, value).Where(held => held.Source is Expression or Parameter).ToList();

        return sure.Count == 0 ? [new Held(Held.Anything)] : sure;
    }

    private IEnumerable<RunAt> RunsAt(object function)
    {
        var ran = isSure ? [] : ranAt.GetValueOrDefault(function, []);

        return frame is null && !isSure && !isApart ? ran.Concat(ranSurely.GetValueOrDefault(function, [])) : ran;
    }

    private RunAt Settled(RunAt run)
    {
        if(run.Sure is not null)
        {
            return run;
        }

        var offered = new Dictionary<Expression, ImmutableHashSet<Held>>(ReferenceEqualityComparer.Instance);

        for(var ambient = run.At; ambient is { IsBoundary: false }; ambient = ambient.Outer)
        {
            if(ambient.Value is { } value)
            {
                offered[value] = [.. Of(value).Where(held => IsOwn(held.Source))];
            }
        }

        return run with { Sure = offered, Within = run.Within is { } within ? Settled(within) : null };
    }

    private bool IsOwn(object source)
    {
        return source switch
        {
            Parameter parameter => member is Method method && method.ParametersList.Contains(parameter),
            ContextBinding clause => member is Method method && method.ContextBindingsList.Contains(clause),
            AmbientValue ambient => ambient.Function is null,
            _ => true,
        };
    }

    private ImmutableHashSet<Held> Apart(Expression value)
    {
        var outer = isApart;
        isApart = true;
        var held = Of(value);
        isApart = outer;
        return held;
    }

    private ImmutableHashSet<Held> SureBy(Holdings state, LocalVariable local)
    {
        var held = unsettled.Contains(Named(local)) ? Held.Nothing : HeldBy(state, SureOf(Named(local)));

        return IsSource(local) ? held.Add(new Held(local)) : held;
    }

    private ImmutableHashSet<Held> ValuesOf(Holdings state, IEnumerable<Held> sure, IMistType type)
    {
        return IsUnsure(state) || !AreFieldsSure ? Held.Nothing : changeability.Narrowed([.. Values(sure)], type);
    }

    private static IEnumerable<Held> Values(IEnumerable<Held> sure)
    {
        return sure.Where(held => held.Source is not Expression).Select(held => held.Source is InstancePart part ? held with { Source = new InstancePart(part.Place.TrimEnd(OfSure)) } : held);
    }

    private Holdings OnlySure(Holdings state)
    {
        return state.Keys.OfType<FieldSlot>().Where(slot => !IsBeside(slot)).Aggregate(state, (current, slot) => current.SetItem(slot,
            IsUnsure(state) || !AreFieldsSure ? Held.Nothing : [.. Values(HeldBy(state, SlotOf(SureIn(slot.Name))))]));
    }

    private Holdings Copy(Holdings before, Holdings after, IEnumerable<(Expression Target, Expression Value)> stores, bool mayKeep = false)
    {
        foreach(var (target, value) in IsOrdered && !IsAwaited(after) ? stores : [])
        {
            var local = target is LocalReferenceExpression { Local: { IsRef: false } assigned } ? Named(assigned) : null;

            if(local is null && !StoragesOf(target).Contains(Held.This))
            {
                continue;
            }

            LocalVariable slot = local is null ? SlotOf(SureIn(PlaceOf(target))) : SureOf(local);
            var isCopied = local is null ? IsOwnPlace(target) : isSure || !unsettled.Contains(local);
            after = after.SetItem(slot, !isCopied ? Held.Nothing : mayKeep ? [.. Surely(before, value), .. HeldBy(before, slot)] : [.. Surely(before, value)]);
        }

        return after;
    }

    private ImmutableHashSet<Held> BroughtSurely(CalledMember called, Holdings before, ImmutableHashSet<Held> held)
    {
        return [.. held.SelectMany(value => value.Source is not Parameter parameter || (member is Method method && method.ParametersList.Contains(parameter)) ? [value] : Handed(called, before, parameter))];
    }

    private IEnumerable<Held> Handed(CalledMember called, Holdings before, object parameter)
    {
        return called.Arguments.Where(argument => ReferenceEquals(argument.Parameter, parameter)).SelectMany(argument => Surely(before, argument.Value));
    }

    private bool MayReplace(CalledMember called)
    {
        if(!IsOnOwnInstance(called) || called.IsForeign || called.Member is not { } asked)
        {
            return false;
        }

        if(replacing.TryGetValue(asked, out var known))
        {
            return known;
        }

        var found = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<CalledMember>([called]);

        while(!known && pending.TryPop(out var next))
        {
            if(next.IsForeign || next.LocalFunction is not null || next.Member is not { } body || !found.Add(body))
            {
                continue;
            }

            known = next.DeclaringType is not ConcreteType;

            foreach(var node in known ? [] : ReadonlyInference.Roots(body).SelectMany(BodyWalker.DescendantsAndSelf))
            {
                known |= WrittenAt(node, next.DeclaringType).Any(target => StoragesOf(target).Contains(Held.This) && (target.Type is IFunctionType || changeability.Of(target.Type) is not { Count: 0 }));

                foreach(var inner in CallsWrittenAt(node, next.DeclaringType).Where(inner => IsOnOwnInstance(inner) && inner.Member is not (null or Method { Modifiers.IsStatic: true })))
                {
                    pending.Push(inner);
                }
            }
        }

        return replacing[asked] = known;
    }

    private static IEnumerable<CalledMember> CallsWrittenAt(object node, MistType? enclosing)
    {
        return CalledMember.ClosedAt(node, enclosing).Concat(node is AssignmentExpression assignment
            ? Deconstructions.Pairs(assignment).Select(pair => CalledMember.Setting(pair.Target, pair.Value, enclosing)).OfType<CalledMember>().Where(setter => setter.Member is PropertyAccessor { IsAuto: false }) : []);
    }

    private SureSlot SureOf(object named)
    {
        return sures.TryGetValue(named, out var slot) ? slot : sures[named] = new SureSlot(named);
    }

    private sealed class SureSlot(object named) : LocalVariable("", ErrorType.Instance)
    {
        public object Named { get; } = named;
    }
}
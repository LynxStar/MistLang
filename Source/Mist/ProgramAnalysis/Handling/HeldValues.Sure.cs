using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// What a place holds for certain on some path: a function or a value that only plain copies brought there. It is followed beside
/// what the place may hold, and only a function the pass could not follow before is judged by it, so it can add a refusal and never
/// take one away. What came out of a call, was written in part, or was left by a member or a function that is not solved exactly is
/// not sure, and where that cannot be told place by place the whole state is uncertain from there on.
/// </summary>
internal sealed partial class HeldValues
{
    private readonly Dictionary<object, HashSet<RunAt>> ranSurely = new(ReferenceEqualityComparer.Instance);

    private static InstancePart SureIn(string place)
    {
        return new InstancePart(place, IsSure: true);
    }

    private static bool IsBeside(object slot)
    {
        return slot is SureSlot or LeftSlot or InstancePart { IsSure: true };
    }

    private static Holdings Bare(Holdings state)
    {
        var bare = state.RemoveRange(state.Slots.Keys.Where(IsBeside));
        return bare.IsUnsure ? bare with { IsUnsure = false } : bare;
    }

    private static Holdings MadeUnsure(Holdings state)
    {
        return state.IsUnsure ? state : state with { IsUnsure = true };
    }

    private IEnumerable<Held> Surely(Holdings state, Expression value)
    {
        return state.IsUnsure ? [] : Operands.Selected(value).SelectMany(selected => selected switch
        {
            FunctionReferenceExpression or LambdaExpression => [new Held(selected)],
            LocalReferenceExpression { Local: { IsRef: false } local } => SureBy(state, local),
            _ when IsOwnPlace(selected) => HeldBy(state, SureIn(PlaceOf(selected))),
            _ => (IEnumerable<Held>)[],
        });
    }

    private IEnumerable<Held> SureFunctions(Holdings state, Expression value)
    {
        var sure = Surely(state, value).Where(held => held.Source is Expression or Parameter).ToList();

        return sure.Count == 0 ? [new Held(Held.Anything)] : sure;
    }

    private IEnumerable<RunAt> RunsAt(Evaluation scope, object function)
    {
        var ran = scope.IsSure ? [] : ranAt.GetValueOrDefault(function, []);

        return scope.Frame is null && !scope.IsSure && !scope.IsApart ? ran.Concat(ranSurely.GetValueOrDefault(function, [])) : ran;
    }

    private RunAt Settled(Evaluation scope, RunAt run)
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
                offered[value] = [.. Of(scope, value).Where(held => IsOwn(held.Source))];
            }
        }

        return run with { Sure = offered, Within = run.Within is { } within ? Settled(scope, within) : null };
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

    private ImmutableHashSet<Held> Apart(Evaluation scope, Expression value)
    {
        return Of(scope with { IsApart = true }, value);
    }

    private ImmutableHashSet<Held> SureBy(Holdings state, LocalVariable local)
    {
        var held = unsettled.Contains(Named(local)) ? Held.Nothing : HeldBy(state, new SureSlot(Named(local)));

        return IsSource(local) ? held.Add(new Held(local)) : held;
    }

    private ImmutableHashSet<Held> ValuesOf(Holdings state, IEnumerable<Held> sure, IMistType type)
    {
        return state.IsUnsure || !AreFieldsSure ? Held.Nothing : changeability.Narrowed([.. Values(sure)], type);
    }

    private static IEnumerable<Held> Values(IEnumerable<Held> sure)
    {
        return sure.Where(held => held.Source is not Expression).Select(held => held.Source is InstancePart part ? held with { Source = new InstancePart(part.Place) } : held);
    }

    private Holdings OnlySure(Holdings state)
    {
        return state.Slots.Keys.OfType<InstancePart>().Where(slot => !IsBeside(slot)).Aggregate(state, (current, slot) => current.SetItem(slot,
            state.IsUnsure || !AreFieldsSure ? Held.Nothing : [.. Values(HeldBy(state, SureIn(slot.Place)))]));
    }

    private Holdings Copy(Evaluation scope, Holdings before, Holdings after, IEnumerable<(Expression Target, Expression Value)> stores, bool mayKeep = false)
    {
        foreach(var (target, value) in IsOrdered && !IsAwaited(after) ? stores : [])
        {
            var local = target is LocalReferenceExpression { Local: { IsRef: false } assigned } ? Named(assigned) : null;

            if(local is null && !StoragesOf(target).Contains(Held.This))
            {
                continue;
            }

            object slot = local is null ? SureIn(PlaceOf(target)) : new SureSlot(local);
            var isCopied = local is null ? IsOwnPlace(target) : scope.IsSure || !unsettled.Contains(local);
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

    private readonly Dictionary<object, HandlingEffects?> published = new(ReferenceEqualityComparer.Instance);

    private HandlingEffects? Published(CalledMember called)
    {
        return called.Member is not { } target ? null
            : published.TryGetValue(target, out var found) ? found : published[target] = signatureOf(called)?.Effects;
    }

    private bool MayReplace(CalledMember called)
    {
        return IsOnOwnInstance(called) && !called.IsForeign && called.LocalFunction is null && called.Member is not null
            && (called.DeclaringType is not ConcreteType || Published(called)?.MayReplace == true);
    }

    private bool ReplacesInstance(object node)
    {
        return WrittenAt(node, enclosing).Any(target => StoragesOf(target).Contains(Held.This)
                && (target.Type is IFunctionType || changeability.Of(target.Type) is not { Count: 0 }))
            || CallsWrittenAt(node, enclosing).Any(inner => inner.Member is not Method { Modifiers.IsStatic: true } && MayReplace(inner));
    }

    private static IEnumerable<CalledMember> CallsWrittenAt(object node, MistType? enclosing)
    {
        return CalledMember.ClosedAt(node, enclosing).Concat(node is AssignmentExpression assignment
            ? Deconstructions.Pairs(assignment).Select(pair => CalledMember.Setting(pair.Target, pair.Value, enclosing)).OfType<CalledMember>().Where(setter => setter.Member is PropertyAccessor { IsAuto: false }) : []);
    }

    private sealed record SureSlot(object Named);
}
using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class OwnershipFlow
{
    private sealed record ReferenceValue(Place Storage);

    // Values retain their identity when a holder changes; installations belong to scopes, not names.
    private ImmutableHashSet<object> ValuesOf(ImmutableDictionary<Place, ImmutableHashSet<object>> values, Place place)
    {
        return ValuesOf(values, place, []);
    }

    private ImmutableHashSet<object> ValuesOf(ImmutableDictionary<Place, ImmutableHashSet<object>> values, Place place, HashSet<Place> visiting)
    {
        if(!visiting.Add(place))
        {
            return [];
        }

        var found = values.TryGetValue(place, out var held) ? held : ImmutableHashSet.Create<object>(place.Root);
        var result = found.Where(value => value is not ReferenceValue).ToImmutableHashSet();

        foreach(var reference in found.OfType<ReferenceValue>())
        {
            result = result.Union(ValuesOf(values, reference.Storage, visiting));
        }

        if(NonOwningKind(place.Root) is not null)
        {
            result = result.Add(place.Root);
        }

        _ = visiting.Remove(place);
        return result;
    }

    private static ImmutableDictionary<TKey, ImmutableHashSet<object>> MergeValues<TKey>(
        ImmutableDictionary<TKey, ImmutableHashSet<object>> left, ImmutableDictionary<TKey, ImmutableHashSet<object>> right) where TKey : notnull
    {
        foreach(var (key, values) in right)
        {
            left = left.SetItem(key, left.TryGetValue(key, out var prior) ? prior.Union(values) : values);
        }

        return left;
    }

    private static ImmutableDictionary<Place, ImmutableHashSet<object>> JoinValues(
        ImmutableDictionary<Place, ImmutableHashSet<object>> left, ImmutableDictionary<Place, ImmutableHashSet<object>> right)
    {
        return left.Keys.Union(right.Keys).ToImmutableDictionary(place => place, place =>
            (left.TryGetValue(place, out var l) ? l : ImmutableHashSet.Create<object>(place.Root))
            .Union(right.TryGetValue(place, out var r) ? r : ImmutableHashSet.Create<object>(place.Root)));
    }

    private static bool SameValues<TKey>(ImmutableDictionary<TKey, ImmutableHashSet<object>> left,
        ImmutableDictionary<TKey, ImmutableHashSet<object>> right) where TKey : notnull
    {
        return left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var found) && pair.Value.SetEquals(found));
    }

    private State BindValue(State state, LocalVariable local, Expression? source, object fresh, bool assignment = false, State? from = null)
    {
        var places = source is null || TakesLease(local, source)
            ? []
            : LocalOwnership.Sources(source).ToList();

        var values = places.Count == 0
            ? ImmutableHashSet.Create(fresh)
            : local.IsRef && !assignment && places is [var single]
                ? ImmutableHashSet.Create<object>(new ReferenceValue(single))
                : places.Aggregate(ImmutableHashSet<object>.Empty, (set, place) => set.Union(ValuesOf((from ?? state).Values, place)));

        if(assignment && local.IsRef && state.Values.TryGetValue(Place.Of(local), out var targets))
        {
            foreach(var reference in targets.OfType<ReferenceValue>())
            {
                state = WriteReference(state, reference.Storage, values, []);
            }

            return state;
        }

        return Forget(state, local) with { Values = state.Values.SetItem(Place.Of(local), values) };
    }

    private bool TakesLease(LocalVariable local, Expression source)
    {
        var leaves = locals.Selected(source).ToList();
        return !local.IsRef && !LocalOwnership.IsCandidate(local) && Honoured(local) == OwnershipKind.Owned && OwnedSlots.IsOwnedValue(source.Type) && leaves.Count > 0
            && leaves.All(leaf => OwnershipAnalyzer.Unwrapped(leaf) is LocalReferenceExpression { Local: var lent } && DeclaredLease(lent));
    }

    private bool DeclaredLease(LocalVariable local)
    {
        return local is { IsRef: false } && local.Parameter is not { Modifier.IsRef: true } && !IsSelf(local) && Honoured(local) is OwnershipKind.Frozen or OwnershipKind.Borrowed;
    }

    private static State WriteReference(State state, Place storage, ImmutableHashSet<object> values, HashSet<Place> visiting)
    {
        if(!visiting.Add(storage))
        {
            return state;
        }

        if(state.Values.TryGetValue(storage, out var prior) && prior.OfType<ReferenceValue>().Any())
        {
            foreach(var reference in prior.OfType<ReferenceValue>())
            {
                state = WriteReference(state, reference.Storage, values, visiting);
            }

            return state;
        }

        return Forget(state, storage.Root) with { Values = state.Values.SetItem(storage, values) };
    }

    private Expression? PatternSource(object pattern)
    {
        while(parents.TryGetValue(pattern, out var parent))
        {
            switch(parent)
            {
                case IsPatternExpression test:
                    return test.Scrutinee;
                case SwitchExpression choice:
                    return choice.Scrutinee;
                case PropertyPattern property when ReferenceEquals(property.TypeTest, pattern):
                    pattern = parent;
                    break;
                case TypeTestPattern or NegatedPattern or ConjunctionPattern or DisjunctionPattern or SwitchArm:
                    pattern = parent;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    private State Install(State state, object enterNode)
    {
        if(scopes.EnteredAt(enterNode) is not { } scope)
        {
            return state;
        }

        var place = enterNode is Expression expression ? Place.Of(expression) : scope.Binding is { } binding ? Place.Of(binding) : null;
        if(place is null)
        {
            return state;
        }

        var values = ValuesOf(state.Values, place);
        var active = state.Installed.Values.SelectMany(installed => installed).ToImmutableHashSet();
        var pinned = values.Where(value => !active.Contains(value) && value is not LocalVariable { IsContextBound: true } && !(value is LocalVariable local && NonOwningKind(local) is not null)).ToImmutableHashSet();

        object pin(object value)
        {
            return pinned.Contains(value) ? scope.Body : value;
        }

        var renamed = state.Values.ToImmutableDictionary(pair => pair.Key, pair => pair.Value.Select(pin).ToImmutableHashSet());

        if(!renamed.ContainsKey(place))
        {
            renamed = renamed.SetItem(place, values.Select(pin).ToImmutableHashSet());
        }

        var loans = state.Leases.ToImmutableDictionary(pair => pair.Key,
            pair => pair.Value.Select(loan => loan with { Value = pin(loan.Value) }).ToImmutableHashSet());
        return state with
        {
            Values = renamed,
            Leases = loans,
            Awaiting = state.Awaiting.SetItems(state.Awaiting.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Select(loan => loan with { Value = pin(loan.Value) }).ToImmutableHashSet()))),
            Installed = state.Installed.SetItem(scope.Body, values.Select(pin).ToImmutableHashSet()),
        };
    }

    private State LeaveInstallation(State state, Block body)
    {
        if(scopes.Leaving(body) is not { } scope || !state.Installed.TryGetValue(body, out var released))
        {
            return state;
        }

        var remaining = state.Installed.Remove(body);

        if(locals.IsView(scope.Value) || !WithScopes.Releases(scope.Binding?.Type ?? scope.Value.Type))
        {
            return state with { Installed = remaining };
        }

        var liveElsewhere = remaining.Values.SelectMany(values => values).ToImmutableHashSet();
        var places = state.Values.Keys.Concat(OwnershipAnalyzer.Resolved(scope.Value) is LocalReferenceExpression reference ? [Place.Of(reference.Local)] : Array.Empty<Place>());

        foreach(var place in places)
        {
            if(ValuesOf(state.Values, place).Any(value => released.Contains(value) && !liveElsewhere.Contains(value)))
            {
                state = state with { Moved = state.Moved.SetItem(place, new Moved(scope.Value, Dropped: true)) };
            }
        }

        return state with { Installed = remaining };
    }
}
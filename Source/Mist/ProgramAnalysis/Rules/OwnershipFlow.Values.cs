using System.Collections.Immutable;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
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
        var places = source is null || TakesThroughAlias(local, source) ? [] : OwnershipAnalyzer.Selected(source).SelectMany(LocalOwnership.Sources).Distinct().ToList();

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

    private bool TakesThroughAlias(LocalVariable local, Expression source)
    {
        var leaves = locals.Selected(source).ToList();
        return !local.IsRef && local.Ownership == OwnershipKind.Owned && leaves.Count > 0
            && leaves.All(leaf => OwnershipAnalyzer.Unwrapped(leaf) is LocalReferenceExpression { Local.IsRef: true });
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

    private State Install(State state, object enterNode)
    {
        if(scopes.EnteredAt(enterNode) is not { } scope)
        {
            return state;
        }

        var place = enterNode is Expression expression ? PlaceOf(expression) : scope.Binding is { } binding ? Place.Of(binding) : null;
        if(place is null)
        {
            return state;
        }

        var values = ValuesOf(state.Values, place);
        var active = state.Installed.Values.SelectMany(installed => installed).ToImmutableHashSet();
        var pinned = values.Where(value => !active.Contains(value) && !(value is LocalVariable local && NonOwningKind(local) is not null)).ToImmutableHashSet();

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
        state = LeaveOwners(state, body);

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

    private Dictionary<object, List<LocalVariable>>? ownersOf;

    /// <summary>
    /// A block's end drops each owner it declares whose type's Drop runs at scope exit (drop-semantics Requirement 4.1 and
    /// 4.4) and that still holds its value, so a holder declared outside the block that still refers to that value holds a
    /// dropped one until it is re-pointed.
    /// </summary>
    private State LeaveOwners(State state, Block body)
    {
        ownersOf ??= declaringBlocks.GroupBy(pair => pair.Value, ReferenceEqualityComparer.Instance)
            .ToDictionary(group => group.Key!, group => group.Select(pair => pair.Key).ToList(), ReferenceEqualityComparer.Instance);

        foreach(var owner in ownersOf.GetValueOrDefault(body) ?? [])
        {
            if(owner.IsRef || OwnershipAnalyzer.Substructural(owner.Type) is not (SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant)
                || !Tracked(Place.Of(owner)) || RootTiers.Of(owner, locals, tiers) != RootTier.Owned || state.Moved.ContainsKey(Place.Of(owner)))
            {
                continue;
            }

            var released = state.Values.Keys.Where(place => ReferenceEquals(place.Root, owner)).Prepend(Place.Of(owner))
                .SelectMany(place => ValuesOf(state.Values, place)).Append(owner).ToImmutableHashSet();

            foreach(var holder in state.Values.Keys.Where(place => !Inside(place.Root, body) && !state.Moved.ContainsKey(place)).ToList())
            {
                if(ValuesOf(state.Values, holder).Overlaps(released))
                {
                    state = state with { Moved = state.Moved.SetItem(holder, new Moved(body, Dropped: true)) };
                }
            }
        }

        return state;
    }

    private bool Inside(LocalVariable local, Block body)
    {
        for(var node = declaringBlocks.GetValueOrDefault(local); node is not null; node = parents.GetValueOrDefault(node))
        {
            if(ReferenceEquals(node, body))
            {
                return true;
            }
        }

        return false;
    }
}
using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What is true of the places on some path that reaches a point. Moves and grants are kept apart and never
/// folded into one state, because a place moved on one path and lent on another has to pass both rows
/// (ownership-v3 Requirement 21.1).
/// </summary>
internal sealed class OwnershipState(ImmutableDictionary<Place, object> moved, ImmutableHashSet<Grant> grants, ImmutableHashSet<Place>? definitelyMoved = null, ImmutableHashSet<EmptyElement>? emptyElements = null)
{
    public static OwnershipState Empty { get; } = new(ImmutableDictionary<Place, object>.Empty, []);

    public ImmutableDictionary<Place, object> Moved { get; } = moved;

    public ImmutableHashSet<Grant> Grants { get; } = grants;

    private ImmutableHashSet<Place> DefinitelyMoved { get; } = definitelyMoved ?? moved.Keys.ToImmutableHashSet();

    public ImmutableHashSet<EmptyElement> EmptyElements { get; } = emptyElements ?? [];

    public OwnershipState WithEmpty(ImmutableHashSet<EmptyElement> empty)
    {
        return ReferenceEquals(empty, EmptyElements) ? this : new OwnershipState(Moved, Grants, DefinitelyMoved, empty);
    }

    public bool HoldsNoValue(Place place)
    {
        return DefinitelyMoved.Contains(place) || (place.IsField && DefinitelyMoved.Any(moved => moved.IsAncestorOf(place)));
    }

    public OwnershipState Join(OwnershipState other)
    {
        var joined = Moved;

        foreach(var (place, at) in other.Moved)
        {
            if(!joined.ContainsKey(place))
            {
                joined = joined.Add(place, at);
            }
        }

        return new OwnershipState(joined, Grants.Union(other.Grants), DefinitelyMoved.Intersect(other.DefinitelyMoved), EmptyElements.Intersect(other.EmptyElements));
    }

    public bool Same(OwnershipState other)
    {
        return Moved.Count == other.Moved.Count && Moved.Keys.All(other.Moved.ContainsKey) && Grants.SetEquals(other.Grants)
            && DefinitelyMoved.SetEquals(other.DefinitelyMoved) && EmptyElements.SetEquals(other.EmptyElements);
    }

    public OwnershipState Ending(ImmutableArray<object> ends)
    {
        return ends.IsDefaultOrEmpty ? this : new OwnershipState(Moved, Grants.Where(grant => !ends.Contains(grant.Until is RetainedBy retained ? retained.Holder.Root : grant.Until)).ToImmutableHashSet(), DefinitelyMoved, EmptyElements);
    }

    public bool TryTransferRetained(Use use, RetainedDestination? destination, out OwnershipState state)
    {
        state = this;
        if(Grants.IsEmpty || use.Action is not (UseAction.Move or UseAction.Replace or UseAction.Exchange or UseAction.SlotBorrow))
        {
            return true;
        }

        var held = Grants.Where(grant => grant.Until is RetainedBy owner && Holds(use.Place, owner.Holder)).ToArray();
        if(held.Length == 0)
        {
            return true;
        }

        var remaining = Grants.Except(held);
        if(use.Action != UseAction.Replace && !use.EndsRetention)
        {
            if(use.Action != UseAction.Move || destination is null || !held.All(grant => destination.Outlives(grant.Lender.Root)))
            {
                return false;
            }

            remaining = remaining.Union(held.Select(grant =>
            {
                var heldPlace = ((RetainedBy)grant.Until).Holder;
                return grant with { Until = new RetainedBy(new Place(destination.Holder, heldPlace.Path[use.Place.Path.Length..])) };
            }));
        }

        state = new OwnershipState(Moved, remaining, DefinitelyMoved, EmptyElements);
        return true;
    }

    public OwnershipState Starting(ImmutableArray<Place> places)
    {
        if(places.IsDefaultOrEmpty)
        {
            return this;
        }

        return new OwnershipState(
            Moved.RemoveRange(Moved.Keys.Where(moved => places.Any(place => Holds(place, moved)))),
            Grants.Where(grant => !places.Any(place => Holds(place, grant.Lender))).ToImmutableHashSet(),
            DefinitelyMoved.Except(DefinitelyMoved.Where(moved => places.Any(place => Holds(place, moved)))), EmptyElements);
    }

    public OwnershipState After(Use use, object? callMarker = null)
    {
        if(use.Action == UseAction.Move)
        {
            return new OwnershipState(Moved.SetItem(use.Place, use.At), Grants, DefinitelyMoved.Add(use.Place), EmptyElements);
        }

        if(use.Action is UseAction.Replace or UseAction.Exchange)
        {
            return new OwnershipState(Moved.RemoveRange(Moved.Keys.Where(moved => Holds(use.Place, moved))), Grants,
                DefinitelyMoved.Except(DefinitelyMoved.Where(moved => Holds(use.Place, moved))), EmptyElements);
        }

        if(use.Action == UseAction.End)
        {
            return Starting([use.Place]);
        }

        if(OwnershipTable.Granted(use.Action) is { } tier && (use.Until ?? callMarker) is { } until)
        {
            return new OwnershipState(Moved, Grants.Add(new Grant(use.Place, tier, until, use.At, use.For as ReadThrough?)), DefinitelyMoved, EmptyElements);
        }

        return this;
    }

    private static bool Holds(Place place, Place other)
    {
        return place == other || place.IsAncestorOf(other);
    }
}

internal sealed record RetainedBy(Place Holder);

internal sealed record RetainedDestination(object Holder, Func<object, bool> Outlives);
using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What is true of the places on some path that reaches a point. Moves and grants are kept apart and never
/// folded into one state, because a place moved on one path and lent on another has to pass both rows
/// (ownership-v3 Requirement 21.1).
/// </summary>
internal sealed class OwnershipState(ImmutableDictionary<Place, object> moved, ImmutableHashSet<Grant> grants, ImmutableHashSet<Place>? definitelyMoved = null)
{
    public static OwnershipState Empty { get; } = new(ImmutableDictionary<Place, object>.Empty, []);

    public ImmutableDictionary<Place, object> Moved { get; } = moved;

    public ImmutableHashSet<Grant> Grants { get; } = grants;

    private ImmutableHashSet<Place> DefinitelyMoved { get; } = definitelyMoved ?? moved.Keys.ToImmutableHashSet();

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

        return new OwnershipState(joined, Grants.Union(other.Grants), DefinitelyMoved.Intersect(other.DefinitelyMoved));
    }

    public bool Same(OwnershipState other)
    {
        return Moved.Count == other.Moved.Count && Moved.Keys.All(other.Moved.ContainsKey) && Grants.SetEquals(other.Grants)
            && DefinitelyMoved.SetEquals(other.DefinitelyMoved);
    }

    public OwnershipState Ending(ImmutableArray<object> ends)
    {
        return ends.IsDefaultOrEmpty ? this : new OwnershipState(Moved, Grants.Where(grant => !ends.Contains(grant.Until)).ToImmutableHashSet(), DefinitelyMoved);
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
            DefinitelyMoved.Except(DefinitelyMoved.Where(moved => places.Any(place => Holds(place, moved)))));
    }

    public OwnershipState After(Use use, object? callMarker = null)
    {
        if(use.Action == UseAction.Move)
        {
            return new OwnershipState(Moved.SetItem(use.Place, use.At), Grants, DefinitelyMoved.Add(use.Place));
        }

        if(use.Action is UseAction.Replace or UseAction.Exchange)
        {
            return new OwnershipState(Moved.RemoveRange(Moved.Keys.Where(moved => Holds(use.Place, moved))), Grants,
                DefinitelyMoved.Except(DefinitelyMoved.Where(moved => Holds(use.Place, moved))));
        }

        if(use.Action == UseAction.End)
        {
            return Starting([use.Place]);
        }

        if(OwnershipTable.Granted(use.Action) is { } tier && (use.Until ?? callMarker) is { } until)
        {
            return new OwnershipState(Moved, Grants.Add(new Grant(use.Place, tier, until, use.At, use.For as ReadThrough?)), DefinitelyMoved);
        }

        return this;
    }

    private static bool Holds(Place place, Place other)
    {
        return place == other || place.IsAncestorOf(other);
    }
}
using System.Collections.Immutable;
using Mist.ProgramModel.Model;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What is true of the places on some path that reaches a point. Moves and grants are kept apart and never
/// folded into one state, because a place moved on one path and lent on another has to pass both rows
/// (ownership-v3 Requirement 21.1).
/// </summary>
internal sealed class OwnershipState(ImmutableDictionary<Place, object> moved, ImmutableHashSet<Grant> grants, ImmutableHashSet<Place>? definitelyMoved = null, ImmutableHashSet<SlotFact>? slotFacts = null, ImmutableHashSet<(Place Holder, Place Lender)>? carried = null)
{
    public static OwnershipState Empty { get; } = new(ImmutableDictionary<Place, object>.Empty, []);

    public ImmutableDictionary<Place, object> Moved { get; } = moved;

    public ImmutableHashSet<Grant> Grants { get; } = grants;

    private ImmutableHashSet<Place> DefinitelyMoved { get; } = definitelyMoved ?? moved.Keys.ToImmutableHashSet();

    public ImmutableHashSet<SlotFact> SlotFacts { get; } = slotFacts ?? [];

    public ImmutableHashSet<(Place Holder, Place Lender)> Carried { get; } = carried ?? [];

    public OwnershipState WithSlotFacts(ImmutableHashSet<SlotFact> empty)
    {
        return ReferenceEquals(empty, SlotFacts) ? this : new OwnershipState(Moved, Grants, DefinitelyMoved, empty, Carried);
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

        return new OwnershipState(joined, Grants.Union(other.Grants), DefinitelyMoved.Intersect(other.DefinitelyMoved), SlotFacts.Intersect(other.SlotFacts), Carried.Intersect(other.Carried));
    }

    public bool Same(OwnershipState other)
    {
        return Moved.Count == other.Moved.Count && Moved.Keys.All(other.Moved.ContainsKey) && Grants.SetEquals(other.Grants)
            && DefinitelyMoved.SetEquals(other.DefinitelyMoved) && SlotFacts.SetEquals(other.SlotFacts) && Carried.SetEquals(other.Carried);
    }

    public OwnershipState Ending(ImmutableArray<object> ends)
    {
        return ends.IsDefaultOrEmpty ? this : new OwnershipState(Moved, Grants.Where(grant => !ends.Contains(grant.Until is RetainedBy retained ? retained.Holder.Root : grant.Until)).ToImmutableHashSet(), DefinitelyMoved, SlotFacts, Carried.Except(Carried.Where(pair => ends.Contains(pair.Holder.Root))));
    }

    public OwnershipState ForwardLoan(Place source, Place destination, object at)
    {
        var upstream = Grants.Where(grant => Equals(grant.Until, source.Root) && grant.Tier == Holder.Borrowed).ToList();
        if(source.IsField || upstream.Count == 0)
        {
            return After(new Use(source, Holder.Borrowed, UseAction.Borrow, at, destination.Root));
        }

        var carried = Carried.Where(pair => pair.Holder == source).ToList();
        return new OwnershipState(Moved.SetItem(source, at), Grants.Except(upstream).Union(upstream.Select(grant => grant with { Until = destination.Root })),
            DefinitelyMoved.Add(source), SlotFacts, Carried.Except(carried).Union(carried.Select(pair => (destination, pair.Lender))));
    }

    public bool TryReturnField(Place origin, Place alias, object at, out OwnershipState state)
    {
        state = this;
        var matching = Grants.Where(grant => Equals(grant.Until, alias.Root) && grant.Lender == origin && grant.Tier == Holder.Borrowed).ToList();
        if(alias.IsField || !origin.IsField || !Carried.Contains((alias, origin)) || matching.Count == 0)
        {
            return false;
        }

        var released = new OwnershipState(Moved, Grants.Except(matching), DefinitelyMoved, SlotFacts, Carried.Remove((alias, origin)));
        if(OwnershipWalk.Judge(released, new Use(alias, Holder.Owner, UseAction.Move, at)) is not null
            || OwnershipWalk.Judge(released, new Use(origin, Holder.Owner, UseAction.Replace, at)) is not null)
        {
            return false;
        }

        state = released.After(new Use(alias, Holder.Owner, UseAction.Move, at));
        return true;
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
        var carriedBySource = Carried.Where(pair => Holds(use.Place, pair.Holder)).ToList();
        var next = Carried.Except(carriedBySource);
        if(use.Action != UseAction.Replace && !use.EndsRetention)
        {
            if(use.Action != UseAction.Move || destination is null || !held.All(grant => destination.Outlives(grant.Lender.Root)))
            {
                return false;
            }

            next = next.Union(carriedBySource.Select(pair => (new Place(destination.Holder, pair.Holder.Path[use.Place.Path.Length..]), pair.Lender)));
            remaining = remaining.Union(held.Select(grant =>
            {
                var retained = (RetainedBy)grant.Until;
                return grant with { Until = retained with { Holder = new Place(destination.Holder, retained.Holder.Path[use.Place.Path.Length..]) } };
            }));
        }

        state = new OwnershipState(Moved, remaining, DefinitelyMoved, SlotFacts, next);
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
            DefinitelyMoved.Except(DefinitelyMoved.Where(moved => places.Any(place => Holds(place, moved)))), SlotFacts, Carried.Except(Carried.Where(pair => places.Any(place => Holds(place, pair.Lender)))));
    }

    public OwnershipState After(Use use, object? callMarker = null)
    {
        if(use.Action == UseAction.Move)
        {
            return new OwnershipState(Moved.SetItem(use.Place, use.At), Grants, DefinitelyMoved.Add(use.Place), SlotFacts, Carried);
        }

        if(use.Action is UseAction.Replace or UseAction.Exchange)
        {
            return new OwnershipState(Moved.RemoveRange(Moved.Keys.Where(moved => Holds(use.Place, moved))), Grants,
                DefinitelyMoved.Except(DefinitelyMoved.Where(moved => Holds(use.Place, moved))), SlotFacts, Carried);
        }

        if(use.Action == UseAction.End)
        {
            return Starting([use.Place]);
        }

        if(OwnershipTable.Granted(use.Action) is { } tier && (callMarker ?? use.Until) is { } until)
        {
            // Simultaneous operands see the input tier. Only the grant that outlives the call takes the capture's tier.
            var lastingTier = until is RetainedBy retained ? retained.Tier : tier;
            var next = until switch
            {
                RetainedBy holder => Carried.Add((holder.Holder, use.Place)),
                LocalVariable alias when use.Action == UseAction.Borrow && use.Place.IsField => Carried.Add((new Place(alias), use.Place)),
                _ => Carried,
            };
            return new OwnershipState(Moved, Grants.Add(new Grant(use.Place, lastingTier, until, use.At, use.For as ReadThrough?)), DefinitelyMoved, SlotFacts, next);
        }

        return this;
    }

    private static bool Holds(Place place, Place other)
    {
        return place == other || place.IsAncestorOf(other);
    }
}

internal sealed record RetainedBy(Place Holder, Holder Tier);

internal sealed record RetainedDestination(object Holder, Func<object, bool> Outlives);
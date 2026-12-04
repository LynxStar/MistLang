using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The uses made when an operation takes an operand: one for each place the operand may be, so "one of several
/// places" is written once. <see cref="By"/> is what a taker of the value calls: a by-value argument, the right
/// side of a store, an operand of an operator. It makes no use of a copy, whatever places the copy lists,
/// because a copy was read where it was reached (ownership-v3 Requirement 21.7). <see cref="Location"/> is
/// what a taker of the location calls: the target of a store, a <c>ref</c> argument, a member that runs on a
/// field in place, and the Read a field access makes at its own step. It makes one use for each place,
/// whatever the operand stands as.
/// </summary>
internal static class Takes
{
    public static ImmutableArray<Use> By(Stands operand, UseAction action, object at, BodyView view, object? until = null, UseRole role = UseRole.Operand)
    {
        return operand.As == StandsAs.Copy ? [] : Location(operand, action, at, view, until, role);
    }

    public static ImmutableArray<Use> Location(Stands operand, UseAction action, object at, BodyView view, object? until = null, UseRole role = UseRole.Operand)
    {
        return
        [
            .. operand.Places.Distinct().Select(place => action is UseAction.Move or UseAction.Exchange or UseAction.SlotBorrow && operand.ReadPlaces.Contains(place)
                ? new Use(new Place(new SlotRead(place)), Holder.Frozen, action, at, until, role)
                : new Use(place, view.HolderOf(place), action, at, until, role)),
        ];
    }

    public static ImmutableArray<Call> After(IEnumerable<Stands> operands, params Call[] calls)
    {
        return [.. operands.SelectMany(operand => operand.First), .. calls];
    }
}

// A refused transfer names the read without charging the target or treating it as a capture.
internal sealed record SlotRead(Place Source);
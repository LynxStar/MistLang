using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The uses made when an operation takes an operand: one for each place the operand may be, so "one of several
/// places" is written once. <see cref="By"/> is what a taker of the value calls: a by-value argument, the right
/// side of a store, an operand of an operator. It makes no use of a copy, whatever places the copy lists,
/// because a copy was read where it was reached (ownership-v3 Requirement 21.7). Moving a tuple's elements
/// takes each element, while several places within one element are alternatives. <see cref="Location"/> is
/// what a taker of the location calls: the target of a store, a <c>ref</c> argument, a member that runs on a
/// field in place, and the Read a field access makes at its own step. It makes one use for each place,
/// whatever the operand stands as.
/// </summary>
internal static class Takes
{
    public static ImmutableArray<Use> By(Stands operand, UseAction action, object at, BodyView view, object? until = null, UseRole role = UseRole.Operand)
    {
        if(action == UseAction.Move && operand.HasElements)
        {
            return operand.Alternatives.IsDefault
                ? [.. operand.Elements.SelectMany(element => By(element, action, at, view, until, role))]
                : MovingAlternatives(operand.Alternatives, at, view, until, role);
        }

        return operand.As == StandsAs.Copy ? [] : Location(operand, action, at, view, until, role);
    }

    // A place needs as many moves as one result can make when chosen.
    private static ImmutableArray<Use> MovingAlternatives(ImmutableArray<Stands> alternatives, object at, BodyView view, object? until, UseRole role)
    {
        var moves = new List<Use>();
        var maximums = new Dictionary<Place, int>();

        foreach(var alternative in alternatives)
        {
            var counts = new Dictionary<Place, int>();

            foreach(var move in By(alternative, UseAction.Move, at, view, until, role))
            {
                var count = counts.GetValueOrDefault(move.Place) + 1;
                counts[move.Place] = count;

                if(count > maximums.GetValueOrDefault(move.Place))
                {
                    maximums[move.Place] = count;
                    moves.Add(move);
                }
            }
        }

        return [.. moves];
    }

    public static ImmutableArray<Use> Location(Stands operand, UseAction action, object at, BodyView view, object? until = null, UseRole role = UseRole.Operand)
    {
        return [.. operand.Places.Distinct().Select(place => new Use(place, view.HolderOf(place), action, at, until, role))];
    }

    public static ImmutableArray<Call> After(IEnumerable<Stands> operands, params Call[] calls)
    {
        return [.. operands.SelectMany(operand => operand.First), .. calls];
    }
}
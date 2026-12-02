using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The uses made when an operation takes an operand: one for each place the operand may be, and none for a
/// copy, which was read where it was reached (ownership-v3 Requirement 21.7). Every row that hands an operand
/// to something goes through here, so "one of several places" is written once.
/// </summary>
internal static class Takes
{
    public static ImmutableArray<Use> By(Stands operand, UseAction action, object at, BodyView view, object? until = null, UseRole role = UseRole.Operand)
    {
        return [.. operand.Places.Distinct().Select(place => new Use(place, view.HolderOf(place), action, at, until, role))];
    }

    public static ImmutableArray<Call> After(IEnumerable<Stands> operands, params Call[] calls)
    {
        return [.. operands.SelectMany(operand => operand.First), .. calls];
    }
}
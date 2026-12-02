using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What an expression is to the operation that takes it. Several places mean any of them may be the one, as
/// after <c>a ?? b</c>, and the taking use is then a use of each. A temporary is one place, rooted at the node
/// that yields it.
/// </summary>
internal readonly record struct Stands(StandsAs As, ImmutableArray<Place> Places)
{
    public static Stands Nothing => new(StandsAs.Nothing, []);

    public static Stands Copy => new(StandsAs.Copy, []);

    public static Stands Temporary(object node)
    {
        return new Stands(StandsAs.Temporary, [new Place(node)]);
    }

    public static Stands Of(params Place[] places)
    {
        return new Stands(StandsAs.Places, [.. places]);
    }
}
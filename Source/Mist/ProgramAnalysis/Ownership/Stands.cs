using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What an expression is to the operation that takes it. Several places mean any of them may be the one, as
/// after <c>a ?? b</c>, and the taking use is then a use of each. A temporary is one place, rooted at the node
/// that yields it. <see cref="First"/> holds calls the operand leaves to its taker, which run when the taker
/// does and before it: an inserted <c>Clone()</c> (ownership-v3 Requirement 21.7).
/// </summary>
internal readonly record struct Stands(StandsAs As, ImmutableArray<Place> Places, ImmutableArray<Call> First)
{
    // An assignment result can name separate destination places instead of fields of one tuple place.
    public ImmutableArray<Stands> Elements { get; init; }

    public ImmutableArray<Stands> Alternatives { get; init; }

    public bool HasElements => !Elements.IsDefault || !Alternatives.IsDefault;

    public ImmutableArray<Place> Places
    {
        get => field.IsDefault ? [] : field;
        init;
    } = Places;

    public ImmutableArray<Call> First
    {
        get => field.IsDefault ? [] : field;
        init;
    } = First;

    public static Stands Nothing => new(StandsAs.Nothing, [], []);

    public static Stands Copy => new(StandsAs.Copy, [], []);

    public static Stands Temporary(object node)
    {
        return new Stands(StandsAs.Temporary, [new Place(node)], []);
    }

    public static Stands Of(params Place[] places)
    {
        return new Stands(StandsAs.Places, [.. places], []);
    }
}
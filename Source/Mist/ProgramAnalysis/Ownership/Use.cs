using System.Collections.Immutable;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// One action on one place. <see cref="Until"/> is the local or node whose end ends the grant a lending
/// action makes, or the <see cref="RetainedBy"/> storage that keeps it. Null means the call that makes it, so
/// the grant is gone once the call is judged. <see cref="For"/> is what the use is made for, kept for reports
/// only: the <c>Parameter</c> an argument fills, the member a receiver is called on, the local a lease is bound
/// to, the <see cref="MoveDestination"/> or <see cref="PatternMove"/> of a move, or the
/// <see cref="ReadThrough"/> of a context read. It takes no part in equality, so a use the walk keeps or
/// compares is the same use whatever its report would name.
/// </summary>
internal readonly record struct Use(Place Place, Holder Holder, UseAction Action, object At, object? Until = null, UseRole Role = UseRole.Operand, object? For = null, bool InstalledValue = false)
{
    public RetainedDestination? Destination { get; init; }

    public bool EndsRetention { get; init; }

    public ImmutableArray<Place> DropTargets
    {
        get => field.IsDefault ? [] : field;
        init;
    }

    public bool Equals(Use other)
    {
        return Place == other.Place && Holder == other.Holder && Action == other.Action && Equals(At, other.At) && Equals(Until, other.Until)
            && Role == other.Role && Equals(Destination?.Holder, other.Destination?.Holder) && EndsRetention == other.EndsRetention && DropTargets.SequenceEqual(other.DropTargets);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Place, Holder, Action, At, Until, Role);
    }
}

internal readonly record struct MoveDestination(string Action, string Where);

internal readonly record struct PatternMove(Pattern Origin, MoveDestination? LeaseDestination = null);

internal readonly record struct ReadThrough(IMistType Context, object? Member);

/// <summary>
/// <see cref="Through"/> is the read of the context read that made the grant, kept, like <see cref="Use.For"/>,
/// for the report of a use the grant refuses and out of equality.
/// </summary>
internal readonly record struct Grant(Place Lender, Holder Tier, object Until, object At, ReadThrough? Through = null, bool RequiresRestore = false)
{
    public bool Equals(Grant other)
    {
        return Lender == other.Lender && Tier == other.Tier && Equals(Until, other.Until) && Equals(At, other.At) && RequiresRestore == other.RequiresRestore;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Lender, Tier, Until, At, RequiresRestore);
    }
}

internal sealed record Refusal(Use Use, Holder? Holder = null, Place? Moved = null, object? MovedAt = null, Grant? Lent = null, Use? Beside = null);

internal readonly record struct StepRefusals(ImmutableArray<Refusal> Uses, ImmutableArray<RowRefusal> Rows);
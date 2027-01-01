using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// What one operation does when it runs, in the order the walk applies it: the grants of
/// <see cref="Releases"/> end, <see cref="Uses"/> are judged together (ownership-v3 Requirement 21.7), and
/// <see cref="Starts"/> then begin Live whatever state reached the step for them. A step is a list of these
/// because some steps run more than one operation: an inserted clone and then the call that takes it.
/// </summary>
internal sealed record Call
{
    public ArmHandoff? Handoff { get; init; }

    public object? Continues { get; init; }

    public Holder? BindingTierLimit { get; init; }

    public ImmutableArray<object> Releases { get; init; } = [];

    public StorageOperation? Storage { get; init; }

    public ImmutableArray<Use> Uses { get; init; } = [];

    public ImmutableArray<Place> Starts { get; init; } = [];

    public ImmutableArray<RowRefusal> Refused { get; init; } = [];

    public Call Retaining(RetainedDestination? destination)
    {
        return destination is null ? this : this with
        {
            Uses = [.. Uses.Select(use => use.Destination is null ? use with { Destination = destination } : use)],
        };
    }

    public static Call Of(params Use[] uses)
    {
        return new Call { Uses = [.. uses] };
    }
}

internal sealed record ArmHandoff(object Selection, Place Binding);
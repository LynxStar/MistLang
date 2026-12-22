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

    public SlotChange? SlotChange { get; init; }

    public SlotFact? ProvenSlot { get; init; }

    public (SlotFact Slot, object At)? RequiredSlot { get; init; }

    public (Place Holder, Place Lender, object At, bool Whole)? RequiredLoan { get; init; }

    public bool RequiresRestore { get; init; }

    public (Place Source, Place Destination, object At)? ForwardLoan { get; init; }

    public (Place Origin, Place Alias, object At)? ReturnToField { get; init; }

    public ImmutableArray<Place> MayCarryFrom { get; init; } = [];

    public RetainedDestination? Destination { get; init; }

    public bool InvalidatesStorage { get; init; }

    public ImmutableArray<Use> Uses { get; init; } = [];

    public ImmutableArray<Place> Starts { get; init; } = [];

    public ImmutableArray<RowRefusal> Refused { get; init; } = [];

    public static Call Of(params Use[] uses)
    {
        return new Call { Uses = [.. uses] };
    }
}

internal sealed record ArmHandoff(object Selection, Place Binding);
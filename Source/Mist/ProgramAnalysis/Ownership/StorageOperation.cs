using System.Collections.Immutable;

namespace Mist.ProgramAnalysis.Ownership;

internal abstract record StorageOperation;

internal sealed record ProveSlot(SlotProof Proof) : StorageOperation;

internal sealed record RequireSlot(SlotProof Proof, object At) : StorageOperation;

internal sealed record InvalidateGuards : StorageOperation;

internal abstract record SlotChange(SlotProof Slot, object At) : StorageOperation;

internal sealed record ReplaceSlot(SlotProof Slot, object At, Place? Binding) : SlotChange(Slot, At);

internal sealed record SwapSlots(SlotProof Slot, SlotProof Other, object At) : SlotChange(Slot, At);

internal enum LoanKind
{
    Whole,
    Retained,
}

internal sealed record RequireLoan(Place Holder, Place Lender, object At, LoanKind Kind) : StorageOperation;

internal sealed record CarryLoans(ImmutableArray<Place> Sources) : StorageOperation
{
    public static CarryLoans? From(ImmutableArray<Place> sources)
    {
        return sources.IsEmpty ? null : new CarryLoans(sources);
    }
}

internal record ForwardLoan(Place Source, Place Destination, object At) : StorageOperation;

internal sealed record GrowArray(Place Source, Place Destination, object At) : ForwardLoan(Source, Destination, At);

internal sealed record RestoreField(Place Origin, Place Alias, object At) : StorageOperation;
using Mist.ProgramModel.Model;

namespace Mist.ProgramAnalysis.Ownership;

internal enum SlotProofKind
{
    Absent,
    Overwritable,
    Lender,
}

internal readonly record struct SlotProof(Place Array, LocalVariable? Variable, Int128? Number, SlotProofKind Kind)
{
    public bool Identified => Variable is not null || Number is not null;

    public Place Holder => Number is { } number ? Array.Field(new ArraySlot(number)) : Array;
}
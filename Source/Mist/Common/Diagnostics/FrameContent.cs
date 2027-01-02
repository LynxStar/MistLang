namespace Mist.Common.Diagnostics;

internal sealed class FrameContent(Frame frame) : IFrameContent
{
    public FrameForm Form => frame switch
    {
        LoweringFrame => FrameForm.Lowering,
        SynthesisFrame => FrameForm.Synthesis,
        OperationFrame => FrameForm.Operation,
        InvariantFrame => FrameForm.Invariant,
        StormEntryFrame => FrameForm.StormEntry,
        WithholdingFrame => FrameForm.Withholding,
        TruncatedFrame => FrameForm.Truncated,
        _ => FrameForm.Unknown,
    };

    public string? Reason => frame is LoweringFrame lowering ? lowering.Reason : ((SynthesisFrame)frame).Reason;

    public string? Project => ((OperationFrame)frame).Project;

    public int ReferenceCount => ((OperationFrame)frame).ReferenceChain.Length;

    public string? Package => ((OperationFrame)frame).Package;

    public string? Operation => ((InvariantFrame)frame).Operation.Token;

    public string? Detail => ((InvariantFrame)frame).Detail.Name;

    public int Offset => ((StormEntryFrame)frame).Offset;

    public int Length => ((StormEntryFrame)frame).Length;

    public string? Spelling => ((StormEntryFrame)frame).Spelling;

    public ISlotContent? Member => SlotContent.Of(((WithholdingFrame)frame).Member);

    public ISlotContent? Cause => SlotContent.Of(((WithholdingFrame)frame).Reason);

    public ISlotContent? Offending => SlotContent.Of(((WithholdingFrame)frame).Offending);

    public int Depth => ((TruncatedFrame)frame).Depth;

    public bool IsCyclic => ((TruncatedFrame)frame).Cyclic;

    public string? Reference(int index)
    {
        return ((OperationFrame)frame).ReferenceChain[index];
    }
}
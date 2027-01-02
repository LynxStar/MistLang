namespace Mist.Common.Diagnostics;

internal enum FrameForm
{
    Unknown,
    Lowering,
    Synthesis,
    Operation,
    Invariant,
    StormEntry,
    Withholding,
    Truncated,
}

internal interface IFrameContent
{
    FrameForm Form { get; }

    string? Reason { get; }

    string? Project { get; }

    int ReferenceCount { get; }

    string? Package { get; }

    string? Operation { get; }

    string? Detail { get; }

    int Offset { get; }

    int Length { get; }

    string? Spelling { get; }

    ISlotContent? Member { get; }

    ISlotContent? Cause { get; }

    ISlotContent? Offending { get; }

    int Depth { get; }

    bool IsCyclic { get; }

    string? Reference(int index);
}

internal static class FrameProjection
{
    public static void Write(IJsonSink sink, IFrameContent frame)
    {
        var form = frame.Form;
        sink.StartObject();
        switch(form)
        {
            case FrameForm.Lowering:
                JsonFields.Text(sink, "kind", "lowering");
                JsonFields.Text(sink, "reason", frame.Reason);
                break;
            case FrameForm.Synthesis:
                JsonFields.Text(sink, "kind", "synthesis");
                JsonFields.Text(sink, "reason", frame.Reason);
                break;
            case FrameForm.Operation:
                WriteOperation(sink, frame);
                break;
            case FrameForm.Invariant:
                JsonFields.Text(sink, "kind", "invariant");
                JsonFields.Text(sink, "operation", frame.Operation);
                JsonFields.Text(sink, "detail", frame.Detail);
                break;
            case FrameForm.StormEntry:
                JsonFields.Text(sink, "kind", "stormEntry");
                JsonFields.Number(sink, "offset", frame.Offset);
                JsonFields.Number(sink, "length", frame.Length);
                JsonFields.Text(sink, "spelling", frame.Spelling);
                break;
            case FrameForm.Withholding:
                WriteWithholding(sink, frame);
                break;
            case FrameForm.Truncated:
                JsonFields.Text(sink, "kind", "truncated");
                JsonFields.Number(sink, "depth", frame.Depth);
                JsonFields.Flag(sink, "cyclic", frame.IsCyclic);
                break;
        }

        sink.EndObject();
    }

    private static void WriteOperation(IJsonSink sink, IFrameContent frame)
    {
        JsonFields.Text(sink, "kind", "operation");
        JsonFields.Text(sink, "project", frame.Project);
        JsonFields.OpenArray(sink, "referenceChain");
        var count = frame.ReferenceCount;
        for(var i = 0; i < count; i++)
        {
            sink.Text(frame.Reference(i));
        }

        sink.EndArray();
        JsonFields.Text(sink, "package", frame.Package);
    }

    private static void WriteWithholding(IJsonSink sink, IFrameContent frame)
    {
        JsonFields.Text(sink, "kind", "withholding");
        sink.Name("member");
        SlotProjection.Write(sink, frame.Member);
        sink.Name("reason");
        SlotProjection.Write(sink, frame.Cause);
        sink.Name("offending");
        if(frame.Offending is { } offending)
        {
            SlotProjection.Write(sink, offending);
        }
        else
        {
            sink.Nothing();
        }
    }
}
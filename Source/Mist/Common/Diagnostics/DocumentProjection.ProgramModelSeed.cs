namespace Mist.Common.Diagnostics;

internal interface IProviderContent
{
    string? Provider { get; }

    string? Code { get; }

    string? Severity { get; }
}

internal interface INativeContent : IProviderContent
{
    string? Message { get; }

    IPlace Location { get; }
}

internal interface IOccurrenceContent
{
    int Ordinal { get; }

    string? Code { get; }

    string? Title { get; }

    string? Category { get; }

    string Policy { get; }

    string DefaultSeverity { get; }

    string EffectiveSeverity { get; }

    int Severity { get; }

    string? SeverityReason { get; }

    string? Message { get; }

    int SlotCount { get; }

    int ArgumentCount { get; }

    IPlace Location { get; }

    int RelatedCount { get; }

    int FrameCount { get; }

    int? Cause { get; }

    IProviderContent? Native { get; }

    string Stage { get; }

    string SlotName(int index);

    ISlotContent? Argument(int index);

    string RelatedRole(int index);

    IPlace RelatedLocation(int index);

    IFrameContent Frame(int index);
}

internal interface IDocumentContent
{
    string? Compiler { get; }

    string? Command { get; }

    string? Project { get; }

    string? Outcome { get; }

    int Minimum { get; }

    int DiagnosticCount { get; }

    int NativeCount { get; }

    int Severity(int index);

    IOccurrenceContent Diagnostic(int index);

    INativeContent Native(int index);
}

internal static class DocumentProjection
{
    public static void Write(IJsonSink sink, IDocumentContent document)
    {
        var count = document.DiagnosticCount;
        var minimum = document.Minimum;
        sink.StartObject();
        JsonFields.Text(sink, "schemaVersion", "1.0");
        JsonFields.Text(sink, "compiler", document.Compiler);
        JsonFields.Text(sink, "command", document.Command);
        JsonFields.Text(sink, "project", document.Project);
        JsonFields.Text(sink, "outcome", document.Outcome);
        WriteCounts(sink, document, count, minimum);
        JsonFields.OpenArray(sink, "diagnostics");
        for(var i = 0; i < count; i++)
        {
            OccurrenceProjection.Write(sink, document.Diagnostic(i), minimum);
        }

        sink.EndArray();
        JsonFields.OpenArray(sink, "native");
        var natives = document.NativeCount;
        for(var i = 0; i < natives; i++)
        {
            WriteNative(sink, document.Native(i));
        }

        sink.EndArray();
        sink.EndObject();
    }

    private static void WriteCounts(IJsonSink sink, IDocumentContent document, int count, int minimum)
    {
        var tally = new SeverityTally(minimum);
        for(var i = 0; i < count; i++)
        {
            tally.Add(document.Severity(i));
        }

        JsonFields.OpenObject(sink, "counts");
        JsonFields.Number(sink, "admitted", tally.Admitted);
        JsonFields.Number(sink, "errors", tally.Errors);
        JsonFields.Number(sink, "warnings", tally.Warnings);
        JsonFields.Number(sink, "info", tally.Info);
        JsonFields.Number(sink, "hidden", tally.Hidden);
        sink.EndObject();
    }

    private static void WriteNative(IJsonSink sink, INativeContent native)
    {
        sink.StartObject();
        JsonFields.Text(sink, "provider", native.Provider);
        JsonFields.Text(sink, "code", native.Code);
        JsonFields.Text(sink, "severity", native.Severity);
        JsonFields.Text(sink, "message", native.Message);
        sink.Name("location");
        LocationProjection.Write(sink, native.Location);
        sink.EndObject();
    }
}
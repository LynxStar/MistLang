namespace Mist.Common.Diagnostics;

internal static class OccurrenceProjection
{
    public static void Write(IJsonSink sink, IOccurrenceContent occurrence, int minimum)
    {
        sink.StartObject();
        JsonFields.Number(sink, "ordinal", occurrence.Ordinal);
        JsonFields.Text(sink, "code", occurrence.Code);
        JsonFields.Text(sink, "title", occurrence.Title);
        JsonFields.Text(sink, "category", occurrence.Category);
        JsonFields.Text(sink, "policy", JsonFields.Token(occurrence.Policy));
        JsonFields.OpenObject(sink, "severity");
        JsonFields.Text(sink, "default", JsonFields.Token(occurrence.DefaultSeverity));
        JsonFields.Text(sink, "effective", JsonFields.Token(occurrence.EffectiveSeverity));
        JsonFields.Text(sink, "reason", occurrence.SeverityReason);
        sink.EndObject();
        JsonFields.Text(sink, "message", occurrence.Message);
        WriteArguments(sink, occurrence);
        sink.Name("location");
        LocationProjection.Write(sink, occurrence.Location);
        WriteRelated(sink, occurrence);
        WriteFrames(sink, occurrence);
        sink.Name("cause");
        if(occurrence.Cause is { } cause)
        {
            sink.Number(cause);
        }
        else
        {
            sink.Nothing();
        }

        sink.Name("native");
        WriteProvider(sink, occurrence.Native);
        JsonFields.Text(sink, "stage", JsonFields.Token(occurrence.Stage));
        JsonFields.Flag(sink, "visible", SeverityTally.IsVisible(occurrence.Severity, minimum));
        sink.EndObject();
    }

    private static void WriteArguments(IJsonSink sink, IOccurrenceContent occurrence)
    {
        JsonFields.OpenObject(sink, "arguments");
        var slots = occurrence.SlotCount;
        for(var i = 0; i < slots && i < occurrence.ArgumentCount; i++)
        {
            sink.Name(occurrence.SlotName(i));
            SlotProjection.Write(sink, occurrence.Argument(i));
        }

        sink.EndObject();
    }

    private static void WriteRelated(IJsonSink sink, IOccurrenceContent occurrence)
    {
        JsonFields.OpenArray(sink, "related");
        var count = occurrence.RelatedCount;
        for(var i = 0; i < count; i++)
        {
            sink.StartObject();
            JsonFields.Text(sink, "role", JsonFields.Token(occurrence.RelatedRole(i)));
            sink.Name("location");
            LocationProjection.Write(sink, occurrence.RelatedLocation(i));
            sink.EndObject();
        }

        sink.EndArray();
    }

    private static void WriteFrames(IJsonSink sink, IOccurrenceContent occurrence)
    {
        JsonFields.OpenArray(sink, "frames");
        var count = occurrence.FrameCount;
        for(var i = 0; i < count; i++)
        {
            FrameProjection.Write(sink, occurrence.Frame(i));
        }

        sink.EndArray();
    }

    private static void WriteProvider(IJsonSink sink, IProviderContent? provider)
    {
        if(provider is { } native)
        {
            sink.StartObject();
            JsonFields.Text(sink, "provider", native.Provider);
            JsonFields.Text(sink, "code", native.Code);
            JsonFields.Text(sink, "severity", JsonFields.Token(native.Severity));
            sink.EndObject();
        }
        else
        {
            sink.Nothing();
        }
    }
}
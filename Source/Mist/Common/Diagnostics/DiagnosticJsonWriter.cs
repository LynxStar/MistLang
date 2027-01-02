using System.Text.Json;

namespace Mist.Common.Diagnostics;

public static class DiagnosticJsonWriter
{
    public static byte[] Serialize(DiagnosticDocument document)
    {
        using var stream = new MemoryStream();
        using(var writer = new Utf8JsonWriter(stream))
        {
            DocumentProjection.Write(new Utf8JsonSink(writer), new DocumentReading(document));
        }

        return stream.ToArray();
    }
}
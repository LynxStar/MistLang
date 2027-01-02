using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

internal enum PlaceForm
{
    Absent,
    SourceRange,
    SourcePoint,
    FileOnly,
    Project,
    External,
    Generated,
}

internal interface IPlace
{
    PlaceForm Form { get; }

    string? Path { get; }

    SourceCoordinateSpan Lines { get; }

    int Offset { get; }

    int Length { get; }

    IPlace? Inner { get; }

    string? Assembly { get; }

    string? Symbol { get; }

    string Reason { get; }
}

internal static class LocationProjection
{
    public static void Write(IJsonSink sink, IPlace? location)
    {
        if(location is { } place)
        {
            WritePlace(sink, place);
        }
        else
        {
            sink.Nothing();
        }
    }

    private static void WritePlace(IJsonSink sink, IPlace place)
    {
        var form = place.Form;
        sink.StartObject();
        JsonFields.Text(sink, "kind", Kind(form));
        if(place.Path is { } path)
        {
            JsonFields.Text(sink, "path", path);
        }

        switch(form)
        {
            case PlaceForm.SourceRange:
                WriteLines(sink, place.Lines);
                JsonFields.Number(sink, "offset", place.Offset);
                JsonFields.Number(sink, "length", place.Length);
                break;
            case PlaceForm.SourcePoint:
                WriteLines(sink, place.Lines);
                JsonFields.Number(sink, "offset", place.Offset);
                break;
            case PlaceForm.Project:
                sink.Name("keySpan");
                Write(sink, place.Inner);
                break;
            case PlaceForm.External:
                JsonFields.Text(sink, "assembly", place.Assembly);
                JsonFields.Text(sink, "symbol", place.Symbol);
                break;
            case PlaceForm.Generated:
                WriteLines(sink, place.Lines);
                sink.Name("mapped");
                Write(sink, place.Inner);
                break;
            case PlaceForm.Absent:
                JsonFields.Text(sink, "reason", JsonFields.Token(place.Reason));
                break;
        }

        sink.EndObject();
    }

    private static string Kind(PlaceForm form)
    {
        return form switch
        {
            PlaceForm.SourceRange => "sourceRange",
            PlaceForm.SourcePoint => "sourcePoint",
            PlaceForm.FileOnly => "fileOnly",
            PlaceForm.Project => "project",
            PlaceForm.External => "external",
            PlaceForm.Generated => "generated",
            _ => "absent",
        };
    }

    private static void WriteLines(IJsonSink sink, SourceCoordinateSpan lines)
    {
        JsonFields.Number(sink, "line", lines.Start.Line);
        JsonFields.Number(sink, "column", lines.Start.Column);
        JsonFields.Number(sink, "endLine", lines.End.Line);
        JsonFields.Number(sink, "endColumn", lines.End.Column);
    }
}
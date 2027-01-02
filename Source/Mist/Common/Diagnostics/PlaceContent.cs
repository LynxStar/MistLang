using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

internal sealed class PlaceContent(Location location) : IPlace
{
    public PlaceForm Form => location switch
    {
        SourceRange => PlaceForm.SourceRange,
        SourcePoint => PlaceForm.SourcePoint,
        FileOnly => PlaceForm.FileOnly,
        ProjectLocation => PlaceForm.Project,
        ExternalLocation => PlaceForm.External,
        GeneratedLocation => PlaceForm.Generated,
        _ => PlaceForm.Absent,
    };

    public string? Path => location.Path;

    public SourceCoordinateSpan Lines
    {
        get
        {
            var lines = location.Lines!.Value;
            return new SourceCoordinateSpan(
                new SourceCoordinate(lines.Start.Line, lines.Start.Column), new SourceCoordinate(lines.End.Line, lines.End.Column));
        }
    }

    public int Offset => location is SourceRange range ? range.Offset : ((SourcePoint)location).Offset;

    public int Length => ((SourceRange)location).Length;

    public IPlace? Inner => (location is ProjectLocation project ? project.KeySpan : ((GeneratedLocation)location).Mapped) is { } inner
        ? new PlaceContent(inner)
        : null;

    public string? Assembly => ((ExternalLocation)location).Assembly;

    public string? Symbol => ((ExternalLocation)location).Symbol;

    public string Reason => ((Absent)location).Reason.ToString();
}
namespace Mist.Common.Source;

public sealed class SourceText
{
    private int[]? lineStarts;

    public SourceText(string path, string contents)
    {
        Path = path;
        Contents = contents;
    }

    public string Path { get; }

    public string Contents { get; }

    public string ContentHash => field ??= Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Contents)));

    public ReadOnlySpan<char> GetSpan(SourceSpan span)
    {
        return Contents.AsSpan(span.Start, span.Length);
    }

    public LinePositionSpan ToLinePositionSpan(SourceSpan span)
    {
        lineStarts ??= SourceCoordinates.Index(Contents);
        var coordinates = SourceCoordinates.Project(lineStarts, span.Start, span.End)
            ?? throw new IndexOutOfRangeException();
        return new LinePositionSpan(
            new LinePosition(coordinates.Start.Line, coordinates.Start.Column),
            new LinePosition(coordinates.End.Line, coordinates.End.Column));
    }
}
namespace Mist.Common.Diagnostics;

internal enum LocationShape
{
    Unplaced,
    Range,
    Point,
    ManifestKey,
    MappedOutput,
}

internal interface ISourceFile
{
    string Path { get; }

    int Length { get; }

    bool IsSameFile(ISourceFile other);
}

internal readonly struct LocationReading(LocationShape shape, ISourceFile? file, int offset, int length)
{
    public LocationShape Shape { get; } = shape;

    public ISourceFile? File { get; } = file;

    public int Offset { get; } = offset;

    public int Length { get; } = length;
}

internal static class LocationRules
{
    public static string? Fault(LocationReading location)
    {
        return location.Shape != LocationShape.Unplaced && location.File is { } file
            ? Fault(file, location.Offset, Width(location))
            : null;
    }

    public static string? Fault(ISourceFile file, int start, int length)
    {
        var end = (long)start + length;
        return start < 0 || length < 0 || end > file.Length
            ? $"span [{start}, +{length}) does not fit '{file.Path}' ({file.Length} characters)"
            : null;
    }

    public static bool? Contains(LocationReading outer, LocationReading inner)
    {
        if(!HasExtent(outer) || !HasExtent(inner) || outer.File is not { } file || inner.File is not { } within)
        {
            return null;
        }

        return file.IsSameFile(within) && outer.Offset <= inner.Offset && End(inner) <= End(outer);
    }

    private static bool HasExtent(LocationReading location)
    {
        return location.Shape is LocationShape.Range or LocationShape.Point;
    }

    private static int Width(LocationReading location)
    {
        return location.Shape == LocationShape.Point ? 0 : location.Length;
    }

    private static long End(LocationReading location)
    {
        return (long)location.Offset + Width(location);
    }
}
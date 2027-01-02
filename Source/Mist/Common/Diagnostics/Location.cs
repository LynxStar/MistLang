using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

/// Source positions derive line/column from text; containment uses file identity and offsets,
/// with zero-width points and reason-matched absences.
public abstract record Location
{
    private protected Location()
    {
    }

    public virtual string? Path => null;

    public virtual LinePositionSpan? Lines => null;

    public bool Contains(Location inner)
    {
        return LocationRules.Contains(Reading(), inner.Reading()) ?? Equals(inner);
    }

    internal LocationReading Reading()
    {
        return this switch
        {
            SourceRange range => Reading(LocationShape.Range, range),
            SourcePoint point => new LocationReading(LocationShape.Point, point.File, point.Offset, 0),
            ProjectLocation { KeySpan: { } key } => Reading(LocationShape.ManifestKey, key),
            GeneratedLocation { Mapped: { } mapped } => Reading(LocationShape.MappedOutput, mapped),
            _ => new LocationReading(LocationShape.Unplaced, null, 0, 0),
        };
    }

    private static LocationReading Reading(LocationShape shape, SourceRange range)
    {
        return new LocationReading(shape, range.File, range.Offset, range.Length);
    }
}

public sealed record SourceRange(SourceIdentity File, int Offset, int Length) : Location
{
    public override string Path => File.Path;

    public override LinePositionSpan? Lines => File.Text.ToLinePositionSpan(new SourceSpan(Offset, Length));

    public int End => Offset + Length;
}

public sealed record SourcePoint(SourceIdentity File, int Offset) : Location
{
    public override string Path => File.Path;

    public override LinePositionSpan? Lines => File.Text.ToLinePositionSpan(new SourceSpan(Offset, 0));
}

public sealed record FileOnly(string Path) : Location
{
    public override string Path { get; } = Path;
}

public sealed record ProjectLocation(string ManifestPath, SourceRange? KeySpan) : Location
{
    public override string Path => ManifestPath;

    public override LinePositionSpan? Lines => KeySpan?.Lines;
}

public sealed record ExternalLocation(string Assembly, string Symbol) : Location;

public sealed record GeneratedLocation(string GeneratedPath, LinePositionSpan Native, SourceRange? Mapped) : Location
{
    public override string Path => GeneratedPath;

    public override LinePositionSpan? Lines => Native;
}

public sealed record Absent(AbsenceReason Reason) : Location;

public enum AbsenceReason
{
    NotYetAttached,
    TestOrigin,
    SyntheticWithoutRoot,
    OutOfBounds,
    Unavailable,
}
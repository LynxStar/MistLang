using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

internal enum OriginForm
{
    Unknown,
    Parsed,
    Test,
    Synthetic,
}

internal enum OriginAbsence
{
    NotYetAttached,
    TestOrigin,
    SyntheticWithoutRoot,
    OutOfBounds,
    Unavailable,
}

internal interface IOriginReader
{
    OriginForm FormOf(NodeOrigin origin);

    ISourceFile SourceOf(NodeOrigin parsed);

    NodeOrigin? ParentOf(NodeOrigin synthetic);

    string ReasonOf(NodeOrigin synthetic);
}

internal sealed class OriginTrace(
    ISourceFile? file, OriginAbsence absence, string? fault, IReadOnlyList<string> reasons, int? cutDepth, bool isCyclic)
{
    public ISourceFile? File { get; } = file;

    public OriginAbsence Absence { get; } = absence;

    public string? Fault { get; } = fault;

    public IReadOnlyList<string> Reasons { get; } = reasons;

    public int? CutDepth { get; } = cutDepth;

    public bool IsCyclic { get; } = isCyclic;
}

internal static class OriginChain
{
    private const int Limit = 100;

    public static OriginTrace Resolve(NodeOrigin? origin, int start, int length, IOriginReader reader)
    {
        var reasons = new List<string>();
        if(origin is null)
        {
            return Missing(OriginAbsence.NotYetAttached, reasons);
        }

        return reader.FormOf(origin) == OriginForm.Synthetic
            ? Follow(origin, start, length, reader, reasons)
            : AtRoot(origin, start, length, reader, reasons);
    }

    private static OriginTrace Follow(NodeOrigin synthetic, int start, int length, IOriginReader reader, List<string> reasons)
    {
        var visited = new List<NodeOrigin> { synthetic };
        reasons.Add(reader.ReasonOf(synthetic));
        var current = reader.ParentOf(synthetic);
        for(var depth = 1; depth <= Limit; depth++)
        {
            if(current is null)
            {
                return Missing(OriginAbsence.SyntheticWithoutRoot, reasons);
            }

            if(reader.FormOf(current) != OriginForm.Synthetic)
            {
                return AtRoot(current, start, length, reader, reasons);
            }

            if(visited.Exists(earlier => ReferenceEquals(earlier, current)))
            {
                return new OriginTrace(null, OriginAbsence.SyntheticWithoutRoot, null, reasons, depth, isCyclic: true);
            }

            visited.Add(current);
            reasons.Add(reader.ReasonOf(current));
            current = reader.ParentOf(current);
        }

        return new OriginTrace(null, OriginAbsence.SyntheticWithoutRoot, null, reasons, Limit, isCyclic: false);
    }

    private static OriginTrace AtRoot(NodeOrigin root, int start, int length, IOriginReader reader, List<string> reasons)
    {
        switch(reader.FormOf(root))
        {
            case OriginForm.Parsed:
                var file = reader.SourceOf(root);
                return LocationRules.Fault(file, start, length) is { } fault
                    ? new OriginTrace(null, OriginAbsence.OutOfBounds, fault, reasons, null, isCyclic: false)
                    : new OriginTrace(file, OriginAbsence.Unavailable, null, reasons, null, isCyclic: false);

            case OriginForm.Test:
                return Missing(OriginAbsence.TestOrigin, reasons);

            default:
                return Missing(OriginAbsence.Unavailable, reasons);
        }
    }

    private static OriginTrace Missing(OriginAbsence absence, List<string> reasons)
    {
        return new OriginTrace(null, absence, null, reasons, null, isCyclic: false);
    }
}
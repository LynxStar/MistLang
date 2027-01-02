using System.Collections.Immutable;
using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

/// Converts the verdicts of <see cref="OriginChain"/> and <see cref="LocationRules"/> into locations and frames.
public static class DiagnosticHelper
{
    public static OriginResolution ResolveLocation(Storm.Runtime.SyntaxNode node, Storm.Runtime.SourceSpan? span = null)
    {
        var sourceSpan = span ?? node.Span;
        var trace = OriginChain.Resolve(node.Origin, sourceSpan.Start, sourceSpan.Length, OriginReader.Instance);
        Location location = trace.File is SourceIdentity file
            ? new SourceRange(file, sourceSpan.Start, sourceSpan.Length)
            : new Absent(Reason(trace.Absence));

        return new OriginResolution(location, Frames(trace), trace.Fault);
    }

    public static OriginResolution Place(Location location, ImmutableArray<Frame> frames = default)
    {
        return LocationRules.Fault(location.Reading()) is { } fault
            ? new OriginResolution(new Absent(AbsenceReason.OutOfBounds), frames, fault)
            : new OriginResolution(location, frames);
    }

    private static ImmutableArray<Frame> Frames(OriginTrace trace)
    {
        if(trace.Reasons.Count == 0)
        {
            return [];
        }

        var frames = ImmutableArray.CreateBuilder<Frame>(trace.Reasons.Count + 1);
        foreach(var reason in trace.Reasons)
        {
            frames.Add(new SynthesisFrame(reason));
        }

        if(trace.CutDepth is { } depth)
        {
            frames.Add(new TruncatedFrame(depth, trace.IsCyclic));
        }

        return frames.ToImmutable();
    }

    private static AbsenceReason Reason(OriginAbsence absence)
    {
        return absence switch
        {
            OriginAbsence.NotYetAttached => AbsenceReason.NotYetAttached,
            OriginAbsence.TestOrigin => AbsenceReason.TestOrigin,
            OriginAbsence.SyntheticWithoutRoot => AbsenceReason.SyntheticWithoutRoot,
            OriginAbsence.OutOfBounds => AbsenceReason.OutOfBounds,
            _ => AbsenceReason.Unavailable,
        };
    }
}
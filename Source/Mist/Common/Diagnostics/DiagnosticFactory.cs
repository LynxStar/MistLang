using System.Collections.Immutable;
using Mist.Common.Source;

namespace Mist.Common.Diagnostics;

/// <summary>
/// The only construction path for an occurrence. It checks the arguments against the descriptor's
/// slot schema and never throws: a breach yields the intended occurrence rendered through the
/// fallback text plus one internal compiler error naming the descriptor and the producing stage,
/// and a span that did not fit its file yields the occurrence with an absent location plus one
/// internal compiler error naming the producer. No location is ever fabricated.
/// </summary>
public static class DiagnosticFactory
{
    public static Admission Create(
        MistDiagnostic descriptor,
        Location location,
        PipelineStage stage,
        ReadOnlySpan<SlotValue> arguments,
        ImmutableArray<RelatedLocation> related = default,
        ImmutableArray<Frame> frames = default,
        int? cause = null,
        ProviderCode? native = null,
        string? analyzerName = null)
    {
        return Create(descriptor, new OriginResolution(location, frames), stage, arguments, related, cause, native, analyzerName);
    }

    public static Admission Create(
        MistDiagnostic descriptor,
        OriginResolution origin,
        PipelineStage stage,
        ReadOnlySpan<SlotValue> arguments,
        ImmutableArray<RelatedLocation> related = default,
        int? cause = null,
        ProviderCode? native = null,
        string? analyzerName = null)
    {
        var values = arguments.ToImmutableArray();
        var verdict = OccurrenceValidation.Validate(
            origin.BoundsFault, origin.Location.Reading(), Readings(related), new DescriptorArguments(descriptor, values));
        var location = verdict.KeepsLocation ? origin.Location : new Absent(AbsenceReason.OutOfBounds);
        var occurrence = new Diagnostic(
            descriptor, values, descriptor.DefaultSeverity, stage, location, Placed(related, verdict.MisplacedRelated), origin.Frames, analyzerName, native,
            rendersFallback: verdict.RendersFallback, legacyText: null, cause);

        var breaches = ImmutableArray.CreateBuilder<Diagnostic>(verdict.Breaches.Count);
        foreach(var breach in verdict.Breaches)
        {
            var (reported, slots) = Report(breach, descriptor, stage);
            breaches.Add(new Diagnostic(
                reported, slots, DiagnosticSeverity.Error, stage, location, default, origin.Frames, analyzerName, null,
                rendersFallback: false, legacyText: null));
        }

        return new Admission(occurrence, breaches.MoveToImmutable());
    }

    private static (MistDiagnostic Descriptor, ImmutableArray<SlotValue> Arguments) Report(OccurrenceBreach breach, MistDiagnostic descriptor, PipelineStage stage)
    {
        var number = new NameValue(descriptor.Number.Value);
        var producer = new EnumValue(stage.ToString());
        var detail = new TextValue(breach.Detail);

        return breach.Kind == OccurrenceBreachKind.ArgumentSchema
            ? (InternalDiagnostics.ArgumentSchemaBreach, [number, producer, detail])
            : (InternalDiagnostics.LocationOutOfBounds, [producer, number, detail]);
    }

    private static ImmutableArray<LocationReading> Readings(ImmutableArray<RelatedLocation> related)
    {
        return related.IsDefaultOrEmpty ? [] : [.. related.Select(item => item.Location.Reading())];
    }

    private static ImmutableArray<RelatedLocation> Placed(ImmutableArray<RelatedLocation> related, IReadOnlyList<int> misplaced)
    {
        if(misplaced.Count == 0)
        {
            return related;
        }

        var placed = related.ToBuilder();
        foreach(var index in misplaced)
        {
            placed[index] = placed[index] with { Location = new Absent(AbsenceReason.OutOfBounds) };
        }

        return placed.ToImmutable();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0060:Remove unused parameter", Justification = "The span stays in the adapter's signature for the producers Phase 2 migrates; without the text it was computed against it cannot be placed.")]
    internal static Diagnostic Legacy(
        MistDiagnostic descriptor,
        DiagnosticSeverity severity,
        PipelineStage stage,
        string renderedText,
        LinePositionSpan span,
        string compilationUnitPath,
        string? analyzerName = null,
        ProviderCode? native = null)
    {
        return LegacyAt(descriptor, severity, stage, renderedText, LegacyLocation.Map(compilationUnitPath), analyzerName, native);
    }

    internal static Diagnostic LegacyAt(
        MistDiagnostic descriptor,
        DiagnosticSeverity severity,
        PipelineStage stage,
        string renderedText,
        Location location,
        string? analyzerName = null,
        ProviderCode? native = null)
    {
        return new Diagnostic(
            descriptor, [new TextValue(renderedText)], severity, stage, location, default, default, analyzerName, native,
            rendersFallback: false, legacyText: renderedText);
    }
}
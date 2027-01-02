using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

internal enum OccurrenceBreachKind
{
    ArgumentSchema,
    LocationBounds,
}

internal sealed class OccurrenceBreach(OccurrenceBreachKind kind, string detail)
{
    public OccurrenceBreachKind Kind { get; } = kind;

    public string Detail { get; } = detail;
}

internal sealed class OccurrenceVerdict(
    bool keepsLocation, IReadOnlyList<int> misplacedRelated, bool rendersFallback, IReadOnlyList<OccurrenceBreach> breaches)
{
    public bool KeepsLocation { get; } = keepsLocation;

    public IReadOnlyList<int> MisplacedRelated { get; } = misplacedRelated;

    public bool RendersFallback { get; } = rendersFallback;

    public IReadOnlyList<OccurrenceBreach> Breaches { get; } = breaches;
}

internal static class OccurrenceValidation
{
    public static OccurrenceVerdict Validate(
        string? resolvedFault, LocationReading primary, ImmutableArray<LocationReading> related, ISchemaArguments arguments)
    {
        var boundsFault = resolvedFault ?? LocationRules.Fault(primary);
        var keepsLocation = boundsFault is null;
        var misplaced = new List<int>();
        for(var i = 0; i < related.Length; i++)
        {
            if(LocationRules.Fault(related[i]) is { } fault)
            {
                misplaced.Add(i);
                boundsFault ??= fault;
            }
        }

        var breaches = new List<OccurrenceBreach>();
        var schemaFault = ArgumentSchema.Breach(arguments);
        if(schemaFault is not null)
        {
            breaches.Add(new OccurrenceBreach(OccurrenceBreachKind.ArgumentSchema, schemaFault));
        }

        if(boundsFault is not null)
        {
            breaches.Add(new OccurrenceBreach(OccurrenceBreachKind.LocationBounds, boundsFault));
        }

        return new OccurrenceVerdict(keepsLocation, misplaced, schemaFault is not null, breaches);
    }
}
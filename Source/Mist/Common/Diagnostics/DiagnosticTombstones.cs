using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

public static class DiagnosticTombstones
{
    public static readonly ImmutableArray<Tombstone> All =
    [
        new(DiagnosticNumber.Mint("MIST0233"), "Extract through shared binding", "ownership-v3"),
        new(DiagnosticNumber.Mint("MIST0238"), "Owned on substructural type", "ownership-v3"),
    ];
}
using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

public static class DiagnosticTombstones
{
    public static readonly ImmutableArray<Tombstone> All =
    [
        new Tombstone(DiagnosticNumber.Mint("MIST0488"), "Runtime slot value not emitted", "5a5b03c3f74bc34dcad5e90822a5b4450d18e62a"),
        new Tombstone(DiagnosticNumber.Mint("MIST0489"), "Slot read through unknown", "18d4a662eff62340520bc00431df1efa76fe9c36"),
        new Tombstone(DiagnosticNumber.Mint("MIST0491"), "Static storage in a value-routed type", "6ae408682e44ffeeea867009c9a689187edc275f"),
        new Tombstone(DiagnosticNumber.Mint("MIST0493"), "Value-routed abstract implemented at two values", "18d4a662eff62340520bc00431df1efa76fe9c36"),
        new Tombstone(DiagnosticNumber.Mint("MIST0494"), "Runtime closing test under combinator", "ad262e7e9262669d197fedc6e8d0a3b076f7ec63"),
        new Tombstone(DiagnosticNumber.Mint("MIST0495"), "Value-routed type closes constructor constraint", "899bea6647c517203b7be7ce6805cf40c5d7b8d8"),
        new Tombstone(DiagnosticNumber.Mint("MIST0496"), "Zeroed storage of a value-routed struct", "ad262e7e9262669d197fedc6e8d0a3b076f7ec63"),
        new Tombstone(DiagnosticNumber.Mint("MIST0497"), "Overloads coincide in emitted C#", "d0e6f2375ed53ad2e0fc883d73ad90d152f6a3ef"),
        new Tombstone(DiagnosticNumber.Mint("MIST0498"), "Inferred slot nested in an argument", "ccf7b5416f3d44fec8a250dd4f811cc1b3f69238"),
        new Tombstone(DiagnosticNumber.Mint("MIST0501"), "Union constituents coincide in C#", "eb28c4eaebbc7c4bb4dff31bd1d795ae2c9661bb"),
        new Tombstone(DiagnosticNumber.Mint("MIST0503"), "Zeroed storage holds a value-routed struct", "ad262e7e9262669d197fedc6e8d0a3b076f7ec63"),
        new Tombstone(DiagnosticNumber.Mint("MIST0628"), "Value-routed conversion borrows by location", "35d57cc4cbf5d7cac50b2e461e7baa395d3b1ba0"),
    ];
}
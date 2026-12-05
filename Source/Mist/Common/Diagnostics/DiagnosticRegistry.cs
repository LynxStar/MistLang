using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Mist.Common.Diagnostics;

/// Catalog, JSON, policy parsing and rendering share one index to keep descriptor discovery consistent.
public static class DiagnosticRegistry
{
    private static readonly Lazy<RegistryIndex> Built = new(Build, LazyThreadSafetyMode.ExecutionAndPublication);

    public static RegistryIndex Index => Built.Value;

    private static RegistryIndex Build()
    {
        ImmutableArray<RegistryEntry> entries =
        [
            .. EntriesOf(typeof(BackendDiagnostics)),
            .. EntriesOf(typeof(CallableSignatureDiagnostics)),
            .. EntriesOf(typeof(CommandDiagnostics)),
            .. EntriesOf(typeof(CommonDiagnostics)),
            .. EntriesOf(typeof(DeclarationModifierDiagnostics)),
            .. EntriesOf(typeof(DriverDiagnostics)),
            .. EntriesOf(typeof(EntryPointDiagnostics)),
            .. EntriesOf(typeof(HostDiagnostics)),
            .. EntriesOf(typeof(InternalDiagnostics)),
            .. EntriesOf(typeof(LexerDiagnostics)),
            .. EntriesOf(typeof(ParserDiagnostics)),
            .. EntriesOf(typeof(ProgramAnalysisDiagnostics)),
            .. EntriesOf(typeof(ProgramModelDiagnostics)),
        ];

        return new RegistryIndex(entries, DiagnosticTombstones.All);
    }

    private static IEnumerable<RegistryEntry> EntriesOf([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] Type type)
    {
        return type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsInitOnly && field.FieldType == typeof(MistDiagnostic))
            .OrderBy(field => field.MetadataToken)
            .Select(field => new RegistryEntry(type, field.Name, (MistDiagnostic)field.GetValue(null)!));
    }
}
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler;

/// <summary>
/// What the backend writes for a Standard type the CLR already has. An intrinsic type is never
/// emitted as a declaration, so every mention of one is a name the emitter SUBSTITUTES: a keyword, or
/// the CLR type's full name, which is shortened when emitted. The metadata name
/// beside it is what the intrinsic check looks the type up by, so the audit and the emitter
/// cannot name two different types.
/// <see cref="AmbientProvider.WellKnownTypeMap"/> maps the other direction, CLR to Mist, for the
/// types that arrive from metadata.
/// </summary>
internal static class ClrSpelling
{
    public readonly record struct Entry(string? Spelling, string MetadataName, bool IsCovariant = false);

    private static readonly Dictionary<string, Entry> ByMistName = new(StringComparer.Ordinal)
    {
        ["Standard.Int32"] = new("int", "System.Int32"),
        ["Standard.Int64"] = new("long", "System.Int64"),
        ["Standard.UInt32"] = new("uint", "System.UInt32"),
        ["Standard.UInt64"] = new("ulong", "System.UInt64"),
        ["Standard.Int16"] = new("short", "System.Int16"),
        ["Standard.UInt16"] = new("ushort", "System.UInt16"),
        ["Standard.Byte"] = new("byte", "System.Byte"),
        ["Standard.SByte"] = new("sbyte", "System.SByte"),
        ["Standard.Single"] = new("float", "System.Single"),
        ["Standard.Double"] = new("double", "System.Double"),
        ["Standard.Decimal"] = new("decimal", "System.Decimal"),
        ["Standard.Boolean"] = new("bool", "System.Boolean"),
        ["Standard.Char"] = new("char", "System.Char"),
        ["Standard.String"] = new("string", "System.String"),
        ["Standard.Math"] = new("System.Math", "System.Math"),
        ["Standard.Console"] = new("System.Console", "System.Console"),
        ["Standard.Convert"] = new("System.Convert", "System.Convert"),
        ["Standard.Type"] = new("System.Type", "System.Type"),
        ["Standard.Index"] = new("System.Index", "System.Index"),
        ["Standard.Range"] = new("System.Range", "System.Range"),
        ["Standard.Regex"] = new("System.Text.RegularExpressions.Regex", "System.Text.RegularExpressions.Regex"),
        ["Standard.Span<,>"] = new("System.Span", "System.Span`1"),
        ["Standard.ReadOnlySpan<,>"] = new("System.ReadOnlySpan", "System.ReadOnlySpan`1"),
        ["Standard.Task<>"] = new("System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1"),
        ["Standard.ValueTask<>"] = new("System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1"),
        ["Standard.IEnumerable<>"] = new("System.Collections.Generic.IEnumerable", "System.Collections.Generic.IEnumerable`1", IsCovariant: true),
        ["Standard.IEnumerator<>"] = new("System.Collections.Generic.IEnumerator", "System.Collections.Generic.IEnumerator`1", IsCovariant: true),
        ["Standard.List<>"] = new("System.Collections.Generic.List", "System.Collections.Generic.List`1"),
        ["Standard.Array<,>"] = new(Spelling: null, "System.Array"),
        ["Standard.Func<,>"] = new(Spelling: null, "System.Func"),
    };

    private static readonly Dictionary<string, string> MistNameByRuntimeType =
        ByMistName.ToDictionary(entry => entry.Value.MetadataName, entry => entry.Key, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> MistNames => ByMistName.Keys;

    public static string? Spelling(IMistType definition, Func<string, string> qualify)
    {
        return Written(ByMistName.GetValueOrDefault(MistName(definition)).Spelling, qualify);
    }

    public static string? Spelling(WellKnownType type, Func<string, string> qualify)
    {
        return Written(ByMistName.GetValueOrDefault(type.FullyQualifiedName).Spelling, qualify);
    }

    private static string MistName(IMistType definition)
    {
        return (definition is ClassType { IsTargetStored: true, ProjectionSource: { } source } ? source : definition).FullyQualifiedName;
    }

    private static string? Written(string? spelling, Func<string, string> qualify)
    {
        return spelling is not null && spelling.Contains('.') ? qualify(spelling) : spelling;
    }

    public static string? MetadataName(IMistType definition)
    {
        return ByMistName.TryGetValue(MistName(definition), out var entry) ? entry.MetadataName : null;
    }

    public static bool IsCovariant(IMistType definition, TypeParameter parameter)
    {
        return parameter.ClrDeclaresOut || ByMistName.GetValueOrDefault(definition.FullyQualifiedName).IsCovariant;
    }

    public static string DeclaredName(IMistType definition)
    {
        return definition is DeclaredType { ClrMetadataName: { } runtimeType }
            ? MistNameByRuntimeType.GetValueOrDefault(runtimeType, definition.FullyQualifiedName)
            : definition.FullyQualifiedName;
    }

    public static bool IsListed(MistType definition)
    {
        return ByMistName.ContainsKey(MistName(definition));
    }
}
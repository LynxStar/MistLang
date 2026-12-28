using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler;

internal static class ClrSpelling
{
    private static readonly Dictionary<string, string> ByMistName = new(StringComparer.Ordinal)
    {
        ["Standard.Int32"] = "System.Int32",
        ["Standard.Int64"] = "System.Int64",
        ["Standard.UInt32"] = "System.UInt32",
        ["Standard.UInt64"] = "System.UInt64",
        ["Standard.Int16"] = "System.Int16",
        ["Standard.UInt16"] = "System.UInt16",
        ["Standard.Byte"] = "System.Byte",
        ["Standard.SByte"] = "System.SByte",
        ["Standard.Single"] = "System.Single",
        ["Standard.Double"] = "System.Double",
        ["Standard.Decimal"] = "System.Decimal",
        ["Standard.Boolean"] = "System.Boolean",
        ["Standard.Char"] = "System.Char",
        ["Standard.String"] = "System.String",
        ["Standard.Math"] = "System.Math",
        ["Standard.Console"] = "System.Console",
        ["Standard.Convert"] = "System.Convert",
        ["Standard.Type"] = "System.Type",
        ["Standard.Index"] = "System.Index",
        ["Standard.Range"] = "System.Range",
        ["Standard.Regex"] = "System.Text.RegularExpressions.Regex",
        ["Standard.Span<,>"] = "System.Span`1",
        ["Standard.ReadOnlySpan<,>"] = "System.ReadOnlySpan`1",
        ["Standard.Task<>"] = "System.Threading.Tasks.Task`1",
        ["Standard.ValueTask<>"] = "System.Threading.Tasks.ValueTask`1",
        ["Standard.IEnumerable<>"] = "System.Collections.Generic.IEnumerable`1",
        ["Standard.IEnumerator<>"] = "System.Collections.Generic.IEnumerator`1",
        ["Standard.List<>"] = "System.Collections.Generic.List`1",
        ["Standard.Array<,>"] = "System.Array",
        ["Standard.Func<,>"] = "System.Func",
    };

    public static IReadOnlyCollection<string> MistNames => ByMistName.Keys;

    private static string MistName(IMistType definition)
    {
        return (definition is ClassType { IsTargetStored: true, ProjectionSource: { } source } ? source : definition).FullyQualifiedName;
    }

    public static string? MetadataName(IMistType definition)
    {
        return ByMistName.GetValueOrDefault(MistName(definition));
    }

    public static bool IsListed(MistType definition)
    {
        return ByMistName.ContainsKey(MistName(definition));
    }
}
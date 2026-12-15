using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mist.Driver;

/// <summary>
/// The canonical <c>mist.toml</c> paths of the compilations in progress in this process tree, carried to a
/// child <c>dotnet build</c> so that a bridge target's nested <c>mist build</c> can see who started it.
/// </summary>
public static class BuildChain
{
    public const string VariableName = "MIST_BUILD_CHAIN";

    public static ImmutableArray<string> Current()
    {
        return Parse(Environment.GetEnvironmentVariable(VariableName));
    }

    public static ImmutableArray<string> Parse(string? value)
    {
        if(string.IsNullOrEmpty(value))
        {
            return [];
        }

        // Canonical paths are rooted, so '[' distinguishes an encoded array from a path list.
        if(value[0] != '[')
        {
            return [.. value.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)];
        }

        try
        {
            return JsonSerializer.Deserialize(value, BuildChainJsonContext.Default.ImmutableArrayString);
        }
        catch(JsonException)
        {
            return [];
        }
    }

    public static string Format(ImmutableArray<string> chain)
    {
        return chain.Any(path => path.Contains(Path.PathSeparator))
            ? JsonSerializer.Serialize(chain, BuildChainJsonContext.Default.ImmutableArrayString)
            : string.Join(Path.PathSeparator, chain);
    }

    public static ImmutableArray<string> Extend(ImmutableArray<string> chain, string manifestPath)
    {
        return chain.Add(manifestPath);
    }

    public static bool Contains(ImmutableArray<string> chain, string manifestPath)
    {
        return chain.Contains(manifestPath, StringComparer.OrdinalIgnoreCase);
    }

    public static string? CycleThrough(ImmutableArray<string> chain, string manifestPath)
    {
        return Contains(chain, manifestPath) ? string.Join(" -> ", Extend(chain, manifestPath)) : null;
    }
}

[JsonSerializable(typeof(ImmutableArray<string>))]
internal sealed partial class BuildChainJsonContext : JsonSerializerContext;
using System.Text.RegularExpressions;

namespace Mist.Driver;

/// <summary>
/// The names an SDK's own build files read as <c>$(Name)</c>. MSBuild takes every environment variable as a
/// property, so these are the variables that can steer a build, and only the SDK itself has the full list.
/// </summary>
internal static partial class SdkPropertyNames
{
    private static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };

    [GeneratedRegex(@"\$\(\s*([A-Za-z_][A-Za-z0-9_-]*)")]
    private static partial Regex Reference();

    public static HashSet<string> Find(string path, string sdk, IEnumerable<string> folders)
    {
        if(KeyedCacheFile.Read(path, sdk) is { } kept)
        {
            return new HashSet<string>(kept.Split('\n'), StringComparer.OrdinalIgnoreCase);
        }

        var names = Scan(folders);
        KeyedCacheFile.Write(path, sdk, string.Join('\n', names));
        return names;
    }

    private static HashSet<string> Scan(IEnumerable<string> folders)
    {
        return folders
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*", Everywhere))
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".props" or ".targets" or ".tasks" or ".overridetasks")
            .AsParallel()
            .SelectMany(file => Reference().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value).Distinct())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
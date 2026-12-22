using System.Collections.Immutable;
using System.Text.Json;
using Mist.Driver.Contracts;
using NuGet.Versioning;

namespace Mist.Driver;

/// <summary>
/// Keeps the assets file of a successful restore, one per generated project. It is kept only when every package
/// resolved to a version something asked for exactly: a substitute for a version no feed had depends on the feed,
/// which a later restore must ask again.
/// </summary>
internal sealed class PackageRestoreCache(string folder, Func<string, string?> surroundings)
{
    public static readonly PackageRestoreCache Default = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mist", "restore"),
        BuildSurroundings.Capture);

    public string? Surroundings()
    {
        return surroundings(Path.GetTempPath());
    }

    public string? Find(string projectText, string around)
    {
        try
        {
            var path = EntryPath(projectText);
            if(!File.Exists(path))
            {
                return null;
            }

            var entry = File.ReadAllText(path);
            var end = entry.IndexOf('\n');
            return end > 0 && entry[..end] == around && PackagesArePresent(entry[(end + 1)..]) ? entry[(end + 1)..] : null;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Store(string projectText, string around, string assets, ImmutableArray<NuGetPackageReference> declared)
    {
        try
        {
            if(EveryVersionWasRequested(assets, declared))
            {
                _ = Directory.CreateDirectory(folder);
                SdkReferencePathCacheFile.Replace(EntryPath(projectText), $"{around}\n{assets}");
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
    }

    private string EntryPath(string projectText)
    {
        return Path.Combine(folder, $"{BuildSurroundings.Hash([projectText])}.assets");
    }

    private static bool PackagesArePresent(string assets)
    {
        using var document = JsonDocument.Parse(assets);
        var folders = PackageAssets.PackageFolders(document.RootElement, "");
        return Packages(document.RootElement).All(package => File.Exists(
            Path.Combine(PackageAssets.PackageDirectory(document.RootElement, folders, package.Name), ".nupkg.metadata")));
    }

    internal static bool EveryVersionWasRequested(string assets, ImmutableArray<NuGetPackageReference> declared)
    {
        using var document = JsonDocument.Parse(assets);
        var packages = Packages(document.RootElement).ToList();
        var requested = declared
            .Select(package => (Name: package.Name.ToLowerInvariant(), Version: NuGetVersion.Parse(package.Version)))
            .ToHashSet();
        foreach(var package in packages)
        {
            if(!package.Value.TryGetProperty("dependencies", out var dependencies))
            {
                continue;
            }

            foreach(var dependency in dependencies.EnumerateObject())
            {
                if(VersionRange.TryParse(dependency.Value.GetString() ?? "", out var range) && range.MinVersion is { } minimum)
                {
                    _ = requested.Add((dependency.Name.ToLowerInvariant(), minimum));
                }
            }
        }

        return packages.All(package => package.Name.Split('/') is [var name, var version]
            && NuGetVersion.TryParse(version, out var resolved)
            && requested.Contains((name.ToLowerInvariant(), resolved)));
    }

    private static IEnumerable<JsonProperty> Packages(JsonElement root)
    {
        return root.GetProperty("targets").EnumerateObject()
            .SelectMany(target => target.Value.EnumerateObject())
            .Where(library => library.Value.TryGetProperty("type", out var type) && type.GetString() == "package");
    }
}
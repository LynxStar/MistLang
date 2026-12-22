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
            return KeyedCacheFile.Read(EntryPath(projectText), around) is { } assets && PackagesAreUnchanged(assets) ? assets : null;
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
                KeyedCacheFile.Write(EntryPath(projectText), around, assets);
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

    private static bool PackagesAreUnchanged(string assets)
    {
        using var document = JsonDocument.Parse(assets);
        var root = document.RootElement;
        var folders = PackageAssets.PackageFolders(root, "");
        return Packages(root).All(package => PackageAssets.ContentHash(root, package.Name) is { } restored
            && ExtractedHash(PackageAssets.PackageDirectory(root, folders, package.Name)) == restored);
    }

    private static string? ExtractedHash(string packageDirectory)
    {
        var path = Path.Combine(packageDirectory, ".nupkg.metadata");
        if(!File.Exists(path))
        {
            return null;
        }

        using var metadata = JsonDocument.Parse(File.ReadAllText(path));
        return PackageAssets.Text(metadata.RootElement, "contentHash");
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
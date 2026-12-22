using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

[Trait("Tier", "2")]
public sealed class PackageRestoreCacheTests : IDisposable
{
    private static readonly NuGetPackageReference A = new("A", "1.0.0");
    private static readonly NuGetPackageReference B = new("B", "2.0.0");

    private readonly string root = Path.Combine(Path.GetTempPath(), $"mist_restore_cache_{Guid.NewGuid():N}");
    private string? surroundings = "sdk 1";
    private string resolvedDependency = "3.0.0";
    private int restores;

    public void Dispose()
    {
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void AnUnchangedPackageList_IsNotRestoredAgain_AndResolvesTheSame()
    {
        var first = Resolve([A]);
        var second = Resolve([A]);

        Assert.Equal(1, restores);
        Assert.Equal(2, first.AssemblyPaths.Length);
        Assert.Equal<string>(first.AssemblyPaths, second.AssemblyPaths);
        Assert.Equal<ResolvedPackageInfo>(first.Resolved, second.Resolved);
    }

    [Fact]
    public void AChangedPackageList_RestoresAgain()
    {
        _ = Resolve([A]);

        _ = Resolve([A, B]);
        _ = Resolve([A with { Version = "1.0.1" }]);
        _ = Resolve([A], new FrameworkReference("Microsoft.AspNetCore.App"));

        Assert.Equal(4, restores);
    }

    [Fact]
    public void ChangedSurroundings_RestoreAgain()
    {
        _ = Resolve([A]);

        surroundings = "sdk 2";
        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Fact]
    public void SurroundingsThatCannotBeChecked_RestoreEveryTime()
    {
        surroundings = null;

        _ = Resolve([A]);
        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Fact]
    public void APackageRemovedFromItsFolder_RestoresAgain()
    {
        _ = Resolve([A]);

        Directory.Delete(Path.Combine(root, "nuget", "dependency"), recursive: true);
        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Theory]
    [InlineData("""{ "contentHash": "republished" }""")]
    [InlineData("{}")]
    [InlineData("")]
    public void APackageWhoseContentIsNotWhatWasRestored_RestoresAgain(string metadata)
    {
        _ = Resolve([A]);

        Write(metadata, root, "nuget", "a", "1.0.0", ".nupkg.metadata");
        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("")]
    public void ADamagedEntry_RestoresAgain(string contents)
    {
        _ = Resolve([A]);

        var entry = Assert.Single(Directory.GetFiles(Path.Combine(root, "cache")));
        File.WriteAllText(entry, $"{File.ReadLines(entry).First()}\n{contents}");
        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Fact]
    public void AVersionNothingAskedFor_RestoresEveryTime()
    {
        resolvedDependency = "3.0.1";

        _ = Resolve([A]);
        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Fact]
    public void AFailedRestore_IsNotKept()
    {
        _ = Resolve([A], exitCode: 1);

        _ = Resolve([A]);

        Assert.Equal(2, restores);
    }

    [Fact]
    public void AnExplicitRestore_AlwaysRuns()
    {
        _ = Resolve([A]);

        _ = Resolve([A], alwaysRestore: true);

        Assert.Equal(2, restores);
    }

    private PackageResolutionResult Resolve(
        NuGetPackageReference[] packages, FrameworkReference? framework = null, int exitCode = 0, bool alwaysRestore = false)
    {
        return PackageResolver.ResolvePackages(
            [.. packages], framework is null ? [] : [framework], "net10.0", new DiagnosticBag(), null,
            (_, directory) =>
            {
                restores++;
                WriteRestore(directory, packages);
                return new DotnetOutcome(exitCode, "", "", TimedOut: false);
            },
            cache: new PackageRestoreCache(Path.Combine(root, "cache"), _ => surroundings), alwaysRestore: alwaysRestore);
    }

    private void WriteRestore(string directory, NuGetPackageReference[] packages)
    {
        var libraries = packages.Select(package => Library(package.Name, package.Version, """, "dependencies": { "Dependency": "3.0.0" }"""))
            .Append(Library("Dependency", resolvedDependency, ""));
        var hashes = packages.Select(package => $"{package.Name}/{package.Version}").Append($"Dependency/{resolvedDependency}")
            .Select(library => $$"""  "{{library}}": { "sha512": "{{library}}" }""");
        var nuget = System.Text.Json.JsonSerializer.Serialize(Path.Combine(root, "nuget"));
        var assets = $$"""{ "targets": { "net10.0": { {{string.Join(", ", libraries)}} } }, "libraries": { {{string.Join(", ", hashes)}} }, "packageFolders": { {{nuget}}: {} } }""";
        Write(assets, directory, "obj", "project.assets.json");
    }

    private string Library(string name, string version, string more)
    {
        var folder = Path.Combine(root, "nuget", name.ToLowerInvariant(), version);
        Write("", folder, "lib", "net8.0", $"{name}.dll");
        Write($$"""{ "contentHash": "{{name}}/{{version}}" }""", folder, ".nupkg.metadata");
        return $$"""  "{{name}}/{{version}}": { "type": "package", "compile": { "lib/net8.0/{{name}}.dll": {} }{{more}} }""";
    }

    private static void Write(string contents, params string[] path)
    {
        var file = Path.Combine(path);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, contents);
    }
}
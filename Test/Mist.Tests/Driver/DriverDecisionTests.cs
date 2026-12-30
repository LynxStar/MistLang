using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class DriverDecisionTests
{
    [Fact]
    public void OnlyCSharpPassesTheEntryGuard()
    {
        var diagnostics = new DiagnosticBag();
        Assert.Null(CompilerDriver.CheckBackend(BackendId.CSharp, diagnostics));
        Assert.Empty(diagnostics.Admitted);

        var result = CompilerDriver.CheckBackend(new BackendId("llvm"), diagnostics);

        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Null(result.PrimaryOutputArtifactPath);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(DriverDiagnostics.UnknownBackend.Number, error.Number);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("Unknown backend 'llvm'.", error.Message);
    }

    [Theory]
    [InlineData("llvm", "MIST0099")]
    [InlineData("csharp", "MIST0075")]
    public void EntryRefusalPrecedesLoadingAndItsProgressEvents(string backend, string expected)
    {
        var options = new CompilerOptions("app", [], new BackendId(backend), "out", "bin", "app", "app");
        var result = CompilerDriver.Start(options, () =>
        {
            Assert.Equal("csharp", backend);
            return [Path.GetFullPath("app/mist.toml")];
        }, _ => throw new InvalidOperationException("Loading started."));

        Assert.False(result.Succeeded);
        Assert.Equal(expected, Assert.Single(result.Diagnostics).Number.Value);
    }

    [Fact]
    public void InheritedCycleNamesTheNormalizedManifestAndTheWholeChain()
    {
        var manifest = Path.GetFullPath("app/mist.toml");
        var outer = Path.GetFullPath("outer/mist.toml");
        var diagnostics = new DiagnosticBag();
        Assert.Null(CompilerDriver.CheckBuildChain("app", [outer], diagnostics));

        var result = CompilerDriver.CheckBuildChain(Path.Combine("app", "nested", ".."), [outer, manifest], diagnostics);

        Assert.NotNull(result);
        Assert.False(result.Succeeded);
        Assert.Null(result.PrimaryOutputArtifactPath);
        var cycle = Assert.Single(result.Diagnostics);
        Assert.Equal(DriverDiagnostics.ReferenceCycle.Number, cycle.Number);
        Assert.Equal($"Reference cycle: {outer} -> {manifest} -> {manifest}.", cycle.Message);
        Assert.Equal(manifest, cycle.Location.Path);
    }

    [Fact]
    public void OptionsSupplyImportsOnlyWithoutAManifest()
    {
        var root = new ProjectConfiguration("App", "App", []);
        Assert.Equal<string>(["Standard"], CompilerDriver.EffectiveUsings(null, ["Standard"]));
        Assert.Equal<string>([], CompilerDriver.EffectiveUsings(null, default));
        Assert.Equal<string>([], CompilerDriver.EffectiveUsings(root, ["Standard"]));
        Assert.Equal<string>([], CompilerDriver.EffectiveUsings(root with { GlobalUsings = [] }, ["Standard"]));
        Assert.Equal<string>(["App", "Lib"], CompilerDriver.EffectiveUsings(root with { GlobalUsings = ["App", "Lib"] }, ["Standard"]));
    }

    [Theory]
    [InlineData("mist.toml", true, true, null)]
    [InlineData("mist.toml", false, false, "MIST0062")]
    [InlineData("mist.toml", false, true, "MIST0063")]
    [InlineData("other.toml", false, true, "MIST0062")]
    [InlineData("Mist.toml", true, true, "MIST0062")]
    public void ManifestPathDeterminesTheMissingReference(string name, bool exists, bool parentExists, string? expected)
    {
        var folder = Path.GetFullPath("NonExistent");
        var path = Path.Combine(folder, name);

        var failure = ProjectReferenceResolver.ManifestFailure(path, exists, parentExists, "mist.toml", PipelineStage.Driver);

        if(expected is null)
        {
            Assert.Null(failure);
            return;
        }

        var diagnostic = Assert.NotNull(failure).Occurrence;
        Assert.Equal(expected, diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(path, diagnostic.Location.Path);
        Assert.Contains($"'{(expected == "MIST0063" ? folder : path)}'", diagnostic.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Lib/mist.toml")]
    public void SourceReadRetainsItsProject(string? origin)
    {
        var diagnostics = new DiagnosticBag();
        var unit = CompilerDriver.ReadUnit("test.mist", "Probe", "folder", origin, path => $"source of {path}", diagnostics);

        Assert.NotNull(unit);
        Assert.Equal("test.mist", unit.Source.Path);
        Assert.Equal("source of test.mist", unit.Source.Contents);
        Assert.Equal("Probe", unit.NamespaceRoot);
        Assert.Equal("folder", unit.ProjectFolder);
        Assert.Equal(origin, unit.OriginProjectPath);
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Lib/mist.toml")]
    public void UnreadableSourceReportsItsPathAndReason(string? origin)
    {
        const string path = "/nonexistent/path/test.mist";
        var diagnostics = new DiagnosticBag();

        Assert.Null(CompilerDriver.ReadUnit(path, "Probe", "folder", origin, _ => throw new IOException("missing"), diagnostics));

        var error = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0101", error.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(path, error.Location.Path);
        Assert.Equal($"Failed to read source file '{path}': missing", error.Message);
    }
}
using System.Text;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Driver.Generators;

namespace Mist.Tests.Driver.Generators;

[Trait("Tier", "1")]
public sealed class GeneratorSeedsTests
{
    private static readonly string Root = Path.GetFullPath("seed-probe");
    private static readonly string Capture = Path.Combine(Root, "capture");
    private static readonly string Source = Path.Combine(Capture, "Gen.mist");
    private static readonly string Marker = Path.Combine(Capture, SourcePathSelection.GeneratedMarker);
    private static readonly string Manifest = Path.Combine(Root, "consumer", ProjectFileParser.FileName);
    private static readonly string Provenance = Path.Combine(Root, "record.json");

    [Fact]
    public void ValidDeclaredSourcesSelectTheCapturedSetAndReportOnce()
    {
        var files = CreateFiles();
        var diagnostics = new DiagnosticBag();
        var prepared = GeneratorSeeds.Prepare(Consumer(), files, diagnostics);
        Assert.NotNull(prepared);
        Assert.Equal(Capture, prepared.Folder);
        Assert.Equal("Gen.mist", Assert.Single(prepared.Provenance.Outputs).Path);
        var diagnostic = Assert.Single(diagnostics.Admitted);
        Assert.Same(DriverDiagnostics.GeneratorSeedUsed, diagnostic.Descriptor);
        Assert.Equal(new ProjectLocation(Manifest, null), diagnostic.Location);
        Assert.Equal(new PathValue(Capture), Assert.Single(diagnostic.Arguments));
    }

    [Theory]
    [InlineData("tamper")]
    [InlineData("missing-record")]
    [InlineData("bad-record")]
    [InlineData("missing-source")]
    [InlineData("extra-source")]
    [InlineData("escape")]
    [InlineData("missing-marker")]
    public void UnattributableCapturedSetsAreRefused(string damage)
    {
        var files = CreateFiles();
        switch(damage)
        {
            case "tamper": files.Put(Source, "edited"); break;
            case "missing-record": files.Remove(Provenance); break;
            case "bad-record": files.Put(Provenance, "{}"); break;
            case "missing-source": files.Remove(Source); break;
            case "extra-source": files.Put(Path.Combine(Capture, "Extra.mist"), "extra"); break;
            case "escape": files.Put(Provenance, GeneratorProvenance.Serialize(Record() with { Outputs = [new ContentHash("../Gen.mist", "hash")] })); break;
            case "missing-marker": files.Remove(Marker); break;
        }

        var diagnostics = new DiagnosticBag();
        Assert.Null(GeneratorSeeds.Prepare(Consumer(), files, diagnostics));
        Assert.Same(DriverDiagnostics.GeneratorReferenceInvalid, Assert.Single(diagnostics.Admitted).Descriptor);
    }

    [Fact]
    public void NoDeclarationReadsNoFilesAndReportsNoSeed()
    {
        var consumer = Consumer();
        consumer = consumer with { Configuration = consumer.Configuration with { SeedSources = null } };
        var diagnostics = new DiagnosticBag();
        Assert.Null(GeneratorSeeds.Prepare(consumer, CreateFiles(), diagnostics));
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void ProvenanceRoundTripsEveryFieldAndRejectsUnknownVersions()
    {
        var record = Record() with
        {
            Inputs = [new ContentHash("grammar", "input-hash")],
            Arguments = ["one", "two"],
            SeedTool = true,
            Files = [new ContentHash("request.txt", "request-hash")],
            ArtifactPath = "bin/G.dll"
        };
        var parsed = GeneratorProvenance.Deserialize(GeneratorProvenance.Serialize(record))!;
        Assert.Equal(record.ToolchainIdentity, parsed.ToolchainIdentity);
        Assert.Equal(record.GeneratorIdentity, parsed.GeneratorIdentity);
        Assert.Equal(record.ConsumerName, parsed.ConsumerName);
        Assert.Equal(record.ConsumerManifestPath, parsed.ConsumerManifestPath);
        Assert.Equal(record.RunKey, parsed.RunKey);
        Assert.Equal(record.SeedTool, parsed.SeedTool);
        Assert.Equal(record.ArtifactPath, parsed.ArtifactPath);
        Assert.Equal<ContentHash>(record.Inputs, parsed.Inputs);
        Assert.Equal<string>(record.Arguments, parsed.Arguments);
        Assert.Equal<ContentHash>(record.Outputs, parsed.Outputs);
        Assert.Equal<ContentHash>(record.Files, parsed.Files);
        Assert.Null(GeneratorProvenance.Deserialize(GeneratorProvenance.Serialize(record with { Version = 2 })));
    }

    [Fact]
    public void CapturedSourcesCannotCollideWithAGeneratorNamedSeedSources()
    {
        var consumer = Consumer();
        var captured = GeneratorPreparation.Location(consumer, "SeedSources", seedSources: true);
        var generated = GeneratorPreparation.Location(consumer, "SeedSources");
        Assert.NotEqual(captured.Name, generated.Name);
        Assert.NotEqual(captured.Folder, generated.Folder);
    }

    private static GeneratorNode Consumer()
    {
        return new GeneratorNode(Manifest, new ProjectConfiguration("Consumer", "Consumer", [], SeedSources: new SeedSources(Capture, Provenance)));
    }

    private static ProvenanceRecord Record()
    {
        return new ProvenanceRecord("tool", "generator", "Consumer", Manifest, [], [], "run",
            [new ContentHash("Gen.mist", GeneratorProvenance.Hash(Encoding.UTF8.GetBytes("source")))], false);
    }

    private static MemoryGeneratorFiles CreateFiles()
    {
        var files = new MemoryGeneratorFiles();
        files.Write(Marker, []);
        files.Put(Source, "source");
        files.Put(Provenance, GeneratorProvenance.Serialize(Record()));
        return files;
    }
}
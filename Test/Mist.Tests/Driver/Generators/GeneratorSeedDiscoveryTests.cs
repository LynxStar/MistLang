using System.Collections.Immutable;
using System.Text;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Driver.Generators;

namespace Mist.Tests.Driver.Generators;

[Trait("Tier", "2")]
public sealed class GeneratorSeedDiscoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovingAnAcceptedSeedDeclarationKeepsCapturedSourcesOutsideDiscovery(bool referenced)
    {
        var folder = Path.GetFullPath("consumer");
        var manifest = Path.Combine(folder, ProjectFileParser.FileName);
        var capture = Path.Combine(folder, "capture");
        var source = Path.Combine(capture, "nested", "Gen.mist");
        var program = Path.Combine(folder, "Program.mist");
        var provenance = Path.Combine(folder, "record.json");
        var record = new ProvenanceRecord("tool", "generator", "Consumer", manifest, [], [], "run",
            [new ContentHash("nested/Gen.mist", GeneratorProvenance.Hash(Encoding.UTF8.GetBytes("source")))], false);
        var files = new MemoryGeneratorFiles();
        files.Write(program, []);
        files.Put(source, "source");
        files.Write(Path.Combine(capture, SourcePathSelection.GeneratedMarker), []);
        files.Put(provenance, GeneratorProvenance.Serialize(record));
        var consumer = new GeneratorNode(manifest,
            new ProjectConfiguration("Consumer", "Consumer", [], SeedSources: new SeedSources(capture, provenance)));
        var diagnostics = new DiagnosticBag();
        var accepted = GeneratorSeeds.Prepare(consumer, files, diagnostics);
        Assert.NotNull(accepted);
        Assert.Same(DriverDiagnostics.GeneratorSeedUsed, Assert.Single(diagnostics.Admitted).Descriptor);
        var output = Assert.Single(accepted.Provenance.Outputs);
        Assert.Equal("nested/Gen.mist", output.Path);
        Assert.Equal(source, Path.GetFullPath(output.Path, accepted.Folder));
        Assert.Equal<string>([program], discover(consumer.Configuration));

        consumer = consumer with { Configuration = consumer.Configuration with { SeedSources = null } };
        diagnostics = new DiagnosticBag();
        Assert.Null(GeneratorSeeds.Prepare(consumer, files, diagnostics));
        Assert.Empty(diagnostics.Admitted);
        Assert.Equal<string>([program], discover(consumer.Configuration));

        ImmutableArray<string> discover(ProjectConfiguration configuration)
        {
            var candidates = files.Files(folder).Where(path => path.EndsWith(".mist", StringComparison.Ordinal)
                || Path.GetFileName(path) == SourcePathSelection.GeneratedMarker).ToImmutableArray();
            if(!referenced)
            {
                return SourcePathSelection.Select(candidates, folder, Path.Combine(folder, "out"), Path.Combine(folder, "bin"));
            }

            var resolution = ProjectReferenceResolver.Resolve(Path.GetFullPath("root"),
                [new ProjectReference("Consumer", manifest)], new DiagnosticBag(),
                (_, _) => configuration, _ => candidates);
            return Assert.Single(resolution).SourcePaths;
        }
    }
}
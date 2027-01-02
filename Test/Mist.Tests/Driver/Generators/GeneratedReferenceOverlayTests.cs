using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver.Generators;

[Trait("Tier", "2")]
public sealed class GeneratedReferenceOverlayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedProjectsFollowTheConsumersOrdinaryDependencies(bool transitive)
    {
        var libraryManifest = Path.GetFullPath(Path.Combine("Library", ProjectFileParser.FileName));
        var consumerFolder = Path.GetFullPath("Consumer");
        var consumerManifest = Path.Combine(consumerFolder, ProjectFileParser.FileName);
        var rootFolder = transitive ? Path.GetFullPath("Root") : consumerFolder;
        var generatedFolder = Path.Combine(consumerFolder, "out", "generated", "G");
        var library = new ProjectConfiguration("Library", "Library", []);
        var consumer = new ProjectConfiguration("Consumer", "Consumer", [new ProjectReference("Library", libraryManifest)]);
        var rootReferences = transitive ? ImmutableArray.Create(new ProjectReference("Consumer", consumerManifest)) : consumer.References;
        var generated = new ResolvedProjectReference(Path.Combine(generatedFolder, ProjectFileParser.FileName), generatedFolder,
            new ProjectConfiguration("Consumer.Generated.G", "Consumer.Generated.G", [], OutputType: ProjectOutputType.Library),
            [Path.Combine(generatedFolder, "G.mist")]);
        var overlay = ImmutableDictionary<string, ImmutableArray<ResolvedProjectReference>>.Empty.Add(consumerManifest, [generated]);
        var diagnostics = new DiagnosticBag();
        var order = ProjectReferenceResolver.ResolveAll(rootFolder, rootReferences, diagnostics,
            (path, _) => path == libraryManifest ? library : consumer, _ => [], overlay);
        Assert.Equal(transitive ? ["Library", "Consumer.Generated.G", "Consumer"] : ["Library", "Consumer.Generated.G"],
            order.Projects.Select(project => project.Configuration.Name));
        Assert.Same(generated, order.Projects[1]);
        Assert.Empty(diagnostics.Admitted);
    }
}
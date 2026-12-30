using Mist.Backends.CSharpTranspiler;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class CSharpSourcesTests
{
    [Theory]
    [InlineData(ProjectOutputType.Executable, null, 0, true)]
    [InlineData(ProjectOutputType.Executable, 0, 0, true)]
    [InlineData(ProjectOutputType.Library, null, 0, true)]
    [InlineData(ProjectOutputType.Library, 1, 0, true)]
    [InlineData(ProjectOutputType.Library, 0, 0, false)]
    [InlineData(ProjectOutputType.Executable, null, 1, false)]
    public void OnlyAnExplicitlyEmptyLibraryMayOmitSources(ProjectOutputType kind, int? origins, int sources, bool fails)
    {
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var empty = CSharpSources.IsEmptyLibrary(kind, origins);

        var failure = CSharpSources.Check(empty, sources, 3, diagnostics);

        if(!fails)
        {
            Assert.Null(failure);
            Assert.Empty(diagnostics.Admitted);
            return;
        }

        Assert.NotNull(failure);
        Assert.False(failure.Succeeded);
        Assert.Null(failure.PrimaryArtifactPath);
        Assert.Equal(3, failure.EmittedFileCount);
        Assert.Equal(BackendDiagnostics.BuildError.Number, Assert.Single(failure.Diagnostics).Number);
    }
}
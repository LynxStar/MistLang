using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class ReferencedProjectIdentityTests
{
    [Fact]
    public void ReferenceCarriesTheManifestNameAndNamespaceRoot()
    {
        var config = new ProjectConfiguration("Library", "Shared", []);
        var reference = new ResolvedProjectReference("Library/mist.toml", "Library", config, []);

        var project = MistProject.FromReference(reference);

        Assert.Equal("Library", project.AssemblyName);
        Assert.Equal("Shared", project.Name);
    }
}
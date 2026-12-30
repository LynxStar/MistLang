using System.Xml.Linq;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

[Trait("Tier", "4")]
public sealed class ReferencedManifestDependenciesTests
{
    [Fact]
    public void FrameworkDeclaredByAReferencedProjectReachesTheProjectFileOnce()
    {
        var options = new CompilerOptions("App", [], BackendId.CSharp, "out", "bin", "App", "App");
        var lib = new ProjectConfiguration("Lib", "Lib", [], FrameworkReferences: [new FrameworkReference("Microsoft.AspNetCore.App")]);

        var combined = ProjectDependencyUnion.Apply(options, [lib]);
        var project = XDocument.Parse(ProjectFileEmitter.Emit(combined, carriesEntryPoint: true));

        Assert.Equal(
            ["Microsoft.AspNetCore.App"],
            project.Descendants("FrameworkReference").Select(e => e.Attribute("Include")?.Value));
    }
}
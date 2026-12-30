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
        var root = Directory.CreateTempSubdirectory("mist-refdeps-");
        try
        {
            var app = root.CreateSubdirectory("App").FullName;
            var lib = root.CreateSubdirectory("Lib").FullName;
            File.WriteAllText(Path.Combine(app, "mist.toml"), """
                name = "App"
                [references]
                Lib = { path = "../Lib" }
                """);
            File.WriteAllText(Path.Combine(lib, "mist.toml"), """
                name = "Lib"
                [framework_references]
                "Microsoft.AspNetCore.App" = true
                """);

            var options = new CompilerOptions(app, [], BackendId.CSharp, "out", "bin", "App", "App");
            var driver = new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser());
            var result = driver.Compile(options, input =>
            {
                Assert.Contains(input.ResolvedAssemblyPaths, path => Path.GetFileName(path) == "Microsoft.AspNetCore.Http.dll");
                var project = XDocument.Parse(ProjectFileEmitter.Emit(input.Options, carriesEntryPoint: true));
                Assert.Equal(
                    ["Microsoft.AspNetCore.App"],
                    project.Descendants("FrameworkReference").Select(e => e.Attribute("Include")?.Value));
                return new CompilerResult(!input.Diagnostics.HasErrors, null, input.Diagnostics.ToImmutableArray());
            });

            Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
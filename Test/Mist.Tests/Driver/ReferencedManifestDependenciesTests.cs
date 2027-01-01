using System.Xml.Linq;
using Mist.Backends.Contracts;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Tests.Helpers;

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

            var source = Path.Combine(app, "Program.mist");
            File.WriteAllText(source, "namespace App; public class Program { public static void Main() { Lib.Probe.Show(); } }");
            File.WriteAllText(Path.Combine(lib, "Probe.mist"), "namespace Lib; public class Probe { public static void Show() { } }");

            var output = Path.Combine(app, "out");
            var options = new CompilerOptions(app, [source], BackendId.CSharp, output, Path.Combine(app, "bin"), "App", "App");
            var driver = new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser(), ambientTypes: input =>
            {
                Assert.Contains(input.ResolvedAssemblyPaths, path => Path.GetFileName(path) == "Microsoft.AspNetCore.Http.dll");
                return StubAmbientTypeSource.Instance;
            });

            var result = driver.Compile(options);

            Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
            var project = XDocument.Load(Path.Combine(output, "App.csproj"));
            Assert.Equal(
                ["Microsoft.AspNetCore.App"],
                project.Descendants("FrameworkReference").Select(e => e.Attribute("Include")?.Value));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
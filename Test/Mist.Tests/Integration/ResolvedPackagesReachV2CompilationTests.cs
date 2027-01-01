using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Tests.Driver;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class ResolvedPackagesReachV2CompilationTests : IDisposable
{
    private readonly string scratchDir;

    public ResolvedPackagesReachV2CompilationTests()
    {
        scratchDir = Path.Combine(Path.GetTempPath(), "mist-v2pkg-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(scratchDir);
    }

    public void Dispose()
    {
        if(Directory.Exists(scratchDir))
        {
            try { Directory.Delete(scratchDir, recursive: true); } catch { /* best effort */ }
        }

        GC.SuppressFinalize(this);
    }

    private const string UsesAPackageType = """
        using Standard;
        using Newtonsoft.Json;

        namespace PackageProbe;

        public class Probe
        {
            public static void Main()
            {
                int[] data = [1, 2, 3];
                var json = JsonConvert.SerializeObject(data);
                Console.WriteLine(json);
            }
        }
        """;

    [Fact]
    public void PackageTypeInEmittedCSharp_CompilesOnTheStandardPipeline()
    {
        var sourcePath = Path.Combine(scratchDir, "Probe.mist");
        File.WriteAllText(sourcePath, UsesAPackageType);

        var directory = Directory.CreateDirectory(Path.Combine(scratchDir, "newtonsoft.json", "13.0.3", "lib", "net6.0"));
        var assembly = Path.Combine(directory.FullName, "Newtonsoft.Json.dll");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Newtonsoft.Json.dll"), assembly);

        var progress = new RecordingProgressReporter();
        var driver = new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser(), progress);
        var options = new CompilerOptions(
            ProjectFolder: scratchDir,
            SourcePaths: ImmutableArray.Create(sourcePath),
            Backend: new BackendId("csharp"),
            OutputDirectory: Path.Combine(scratchDir, "out"),
            BinDirectory: Path.Combine(scratchDir, "bin"),
            ProjectName: "PackageProbe",
            NamespaceRoot: "PackageProbe",
            Packages: [new NuGetPackageReference("Newtonsoft.Json", "13.0.3")],
            VerboseResolution: true);

        var result = driver.Compile(options, input =>
        {
            Assert.Equal(assembly, Assert.Single(input.ResolvedAssemblyPaths));
            Assert.True(File.Exists(assembly));
            return new StandardPipeline(progress).Execute(input);
        }, restore: (_, folder) => RestoreFixture.Assets(folder, packages: scratchDir));

        var details = progress.DetailsOf("1.5");
        Assert.Equal("Package Resolution", Assert.Single(progress.Events, e => e.Kind == "start" && e.StageId == "1.5").Title);
        Assert.Equal(3, details.Count);
        Assert.Equal("Restored Newtonsoft.Json 13.0.3 (net6.0)", details[0]);
        Assert.Matches(@"^\d+ ms$", details[1]);
        Assert.Equal("1 succeeded, 0 failed", details[2]);

        var errors = result.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => $"  {d.Number.Value}: {d.Message}")
            .ToList();

        Assert.True(
            errors.Count == 0,
            $"A declared package's assemblies did not reach the v2 Roslyn compilation:\n{string.Join("\n", errors)}");
        Assert.True(result.Succeeded);
    }
}
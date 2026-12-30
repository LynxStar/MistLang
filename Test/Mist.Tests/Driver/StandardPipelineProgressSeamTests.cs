using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Lexing;
using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Driver;

/// <summary>
/// The driver-to-pipeline seam: the driver hands its reporter to the pipeline it dispatches to, so one
/// compile reports every stage once, in order, and leaves the build summary to its caller.
/// </summary>
[Trait("Tier", "4")]
public sealed class StandardPipelineProgressSeamTests : IDisposable
{
    private readonly string scratchDir = Path.Combine(Path.GetTempPath(), "mist-v2-progress-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingProgressReporter reporter = new();
    private PipelineInput? observedInput;

    public StandardPipelineProgressSeamTests()
    {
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

    [Fact]
    public void ACompileReportsEveryStageOnceInOrderAndNoSummary()
    {
        var result = Compile("""
            namespace Probe;

            public class Program
            {
                public static void Main()
                {
                    Console.WriteLine("reached");
                }
            }
            """);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics.Select(d => $"{d.Number.Value}: {d.Message}")));
        Assert.Equal(
            ["start 1", "complete 1", "start 2", "complete 2", "start 3", "complete 3", "start 4", "complete 4", "start 5", "complete 5", "start 6", "complete 6"],
            reporter.Sequence);
        Assert.Equal(0, reporter.Summaries);
        var files = reporter.DetailsOf("1");
        Assert.Equal(3, files.Count);
        Assert.Matches(@"^[1-9]\d* stdlib files$", files[0]);
        Assert.Equal("0 referenced project files", files[1]);
        Assert.Equal("1 user files", files[2]);
        Assert.Matches(@"^[1-9]\d* tokens$", Assert.Single(reporter.DetailsOf("2")));
        Assert.Matches(@"^[1-9]\d* AST nodes$", Assert.Single(reporter.DetailsOf("3")));
        Assert.Equal(["1 top-level constructs"], reporter.DetailsOf("4"));
        Assert.Equal(result.PrimaryOutputArtifactPath, reporter.DetailsOf("6")[^1]);
        Assert.NotNull(observedInput);
        Assert.Equal<string>(["Standard"], observedInput.Compilation.GlobalUsings);
        var userUnit = Assert.Single(observedInput.Compilation.Units, unit => !unit.IsStdlib);
        Assert.Equal("Probe", userUnit.NamespaceRoot);
        Assert.Equal(scratchDir, userUnit.ProjectFolder);
        Assert.Equal(Path.Combine(scratchDir, "Program.mist"), userUnit.Source.Path);
        Assert.NotNull(userUnit.Ast);
        Assert.All(observedInput.Compilation.Units.Where(unit => unit.IsStdlib), unit =>
        {
            Assert.Equal("Standard", unit.NamespaceRoot);
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Standard"), unit.ProjectFolder);
            Assert.NotNull(unit.Ast);
        });
    }

    [Fact]
    public void AParseFailureReportsOnlyTheStagesBeforeThePipeline()
    {
        var result = Compile("""
            namespace Probe;

            public class Program
            {
            """);

        Assert.False(result.Succeeded);
        Assert.Equal(["start 1", "complete 1", "start 2", "complete 2", "start 3", "complete 3"], reporter.Sequence);
    }

    [Fact]
    public void ALoadFailureCompletesTheStageItStartedAndStartsNoOther()
    {
        var manifest = Path.Combine(scratchDir, "mist.toml");
        File.WriteAllText(manifest, "name = \"Probe\"\n[references\n");

        var result = Compile("");

        Assert.False(result.Succeeded);
        Assert.Equal(["start 1", "complete 1"], reporter.Sequence);
        Assert.Empty(reporter.DetailsOf("1"));
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(DriverDiagnostics.ProjectTomlError.Number, error.Number);
        Assert.Equal(manifest, error.Location.Path);
        Assert.StartsWith($"Failed to parse project file '{manifest}': ", error.Message);
    }

    [Fact]
    public void AReferenceFailureStopsLoadingAndReachesTheDriverResult()
    {
        File.WriteAllText(Path.Combine(scratchDir, "mist.toml"), """
            name = "Probe"
            [references]
            Absent = { path = "Absent/mist.toml" }
            """);

        var result = Compile("namespace Probe; public class Program { public static void Main() { } }");

        Assert.False(result.Succeeded);
        Assert.Equal(["start 1", "complete 1"], reporter.Sequence);
        Assert.Empty(reporter.DetailsOf("1"));
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("MIST0062", error.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(Path.Combine(scratchDir, "Absent", "mist.toml"), error.Location.Path);
    }

    private sealed class NoResolution : IResolutionDiagnosticListener
    {
        public void Receive(Diagnostic diagnostic)
        {
            Assert.Fail(diagnostic.Message);
        }
    }

    private CompilerResult Compile(string source)
    {
        var sourcePath = Path.Combine(scratchDir, "Program.mist");
        File.WriteAllText(sourcePath, source);

        var driver = new CompilerDriver(new MistLexer(), new MistParser(), reporter, new NoResolution(), ambientTypes: input =>
        {
            observedInput = input;
            return StubAmbientTypeSource.Instance;
        });

        return driver.Compile(new CompilerOptions(
            ProjectFolder: scratchDir,
            SourcePaths: [sourcePath],
            Backend: new BackendId("csharp"),
            OutputDirectory: Path.Combine(scratchDir, "out"),
            BinDirectory: Path.Combine(scratchDir, "bin"),
            ProjectName: "Probe",
            NamespaceRoot: "Probe",
            GlobalUsings: ["Standard"]));
    }
}
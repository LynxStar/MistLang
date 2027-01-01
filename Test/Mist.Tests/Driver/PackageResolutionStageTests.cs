using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;
using Mist.Tests.Helpers;

namespace Mist.Tests.Driver;

[Trait("Tier", "4")]
public sealed class PackageResolutionStageTests : IDisposable
{
    private readonly string scratchDir;

    public PackageResolutionStageTests()
    {
        scratchDir = Path.Combine(
            Path.GetTempPath(),
            "mist-pkgstage-" + Guid.NewGuid().ToString("N"));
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

    private CompilerOptions CreateOptions(
        string source,
        ImmutableArray<NuGetPackageReference> packages = default,
        ImmutableArray<FrameworkReference> frameworkReferences = default,
        bool verboseResolution = false,
        string fileName = "Program.mist")
    {
        var userPath = Path.Combine(scratchDir, fileName);
        File.WriteAllText(userPath, source);

        var outputDir = Path.Combine(scratchDir, "output");
        var binDir = Path.Combine(scratchDir, "bin");
        _ = Directory.CreateDirectory(outputDir);
        _ = Directory.CreateDirectory(binDir);

        return new CompilerOptions(
            ProjectFolder: scratchDir,
            SourcePaths: ImmutableArray.Create(userPath),
            Backend: new BackendId("csharp"),
            OutputDirectory: outputDir,
            BinDirectory: binDir,
            ProjectName: "TestProject",
            NamespaceRoot: "TestProject",
            Packages: packages,
            FrameworkReferences: frameworkReferences,
            VerboseResolution: verboseResolution);
    }

    private const string MinimalProgram = """
        namespace TestNs;
        public class Foo {
            public static void Main() { }
        }
        """;

    [Fact]
    public void ResolutionError_IsReportedInStageOrder_AndLeavesTheEntryGateToTheStagesAroundIt()
    {
        const string sourceThatDoesNotParse = """
            namespace TestNs;
            public class Foo {
                public static void Main() {
            """;

        var timeline = new Timeline();
        var driver = CreateDriver(timeline);
        var options = CreateOptions(
            sourceThatDoesNotParse,
            packages: [new NuGetPackageReference("Missing", "bogus-ver")]);
        options = options with { SourcePaths = [Path.Combine(scratchDir, "Absent.mist"), .. options.SourcePaths] };

        var result = driver.Compile(options);

        Assert.Equal(["start 1", "complete 1", "receive MIST0036", "start 2", "complete 2", "start 3", "complete 3"], timeline.Events);
        Assert.False(result.Succeeded);
        Assert.Equal(
            ["MIST0101", "MIST0036", "MIST0123"],
            result.Diagnostics.Select(d => d.Number.Value));
    }

    [Fact]
    public void ResolutionFailures_ReachTheListenerOneByOneBeforeLexing_AndStayInTheResult()
    {
        var timeline = new Timeline();
        var driver = CreateDriver(timeline);
        var options = CreateOptions(
            """
            using SomePackage.Models;
            namespace TestNs;
            public class Foo {
                public static void Main() {
                    var x = new Widget();
                }
            }
            """,
            packages: [new NuGetPackageReference("BadA", "not-valid"), new NuGetPackageReference("BadB", "also-not-valid")],
            frameworkReferences: [new FrameworkReference("Not.A.Framework")]);

        var result = driver.Compile(options);

        Assert.Equal(
            ["start 1", "complete 1", "receive MIST0036", "receive MIST0036", "receive MIST0035", "start 2"],
            timeline.Events.Take(6));
        Assert.Contains("BadA", timeline.Received[0].Message);
        Assert.Contains("BadB", timeline.Received[1].Message);
        Assert.Contains("Not.A.Framework", timeline.Received[2].Message);
        Assert.Equal(["complete 2", "start 3", "complete 3", "start 4", "complete 4", "start 5", "complete 5"], timeline.Events.Skip(6));
        Assert.Null(result.PrimaryOutputArtifactPath);
        Assert.False(result.Succeeded);
        Assert.Equal(["MIST0036", "MIST0036", "MIST0035", "MIST0293", "MIST0298"], result.Diagnostics.Select(d => d.Number.Value));
        Assert.Contains("SomePackage.Models", result.Diagnostics[3].Message);
        Assert.Contains("Widget", result.Diagnostics[4].Message);
        for(var i = 0; i < 3; i++)
        {
            Assert.Same(timeline.Received[i], result.Diagnostics[i]);
        }
    }

    [Fact]
    public void VerboseResolution_DeliversTheFailureInsideTheStage()
    {
        var timeline = new Timeline();
        var driver = CreateDriver(timeline);
        var options = CreateOptions(
            MinimalProgram,
            packages: [new NuGetPackageReference("BadPkg", "not-valid")],
            verboseResolution: true);

        var result = driver.Compile(options);

        Assert.Equal(
            ["start 1", "complete 1", "start 1.5", "receive MIST0036", "complete 1.5", "start 2", "complete 2",
             "start 3", "complete 3", "start 4", "complete 4", "start 5", "complete 5"],
            timeline.Events);
        Assert.False(result.Succeeded);
        Assert.Null(result.PrimaryOutputArtifactPath);
        var error = Assert.Single(result.Diagnostics);
        Assert.Same(Assert.Single(timeline.Received), error);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("BadPkg", error.Message);
    }

    private static CompilerDriver CreateDriver(Timeline timeline)
    {
        return new CompilerDriver(new Mist.Lexing.MistLexer(), new Mist.Parsing.MistParser(), timeline, timeline, ambientTypes: _ => StubAmbientTypeSource.Instance);
    }

    private sealed class Timeline : ICompilationProgressReporter, IResolutionDiagnosticListener
    {
        public List<string> Events { get; } = [];

        public List<Diagnostic> Received { get; } = [];

        public void ReportStageStart(string stageId, string title)
        {
            if(stageId == "1.5")
            {
                Assert.Equal("Package Resolution", title);
            }

            Events.Add($"start {stageId}");
        }

        public void ReportStageComplete(string stageId, TimeSpan elapsed, IReadOnlyList<string> details)
        {
            Events.Add($"complete {stageId}");
        }

        public void ReportBuildSummary(bool succeeded, int errorCount, int warningCount, TimeSpan totalElapsed)
        {
            Events.Add("summary");
        }

        public void Receive(Diagnostic diagnostic)
        {
            Events.Add($"receive {diagnostic.Number.Value}");
            Received.Add(diagnostic);
        }
    }
}
using Mist.CLI.Output;

namespace Mist.CLI.Tests.Output;

[Trait("Tier", "2")]
public class ConsoleProgressReporterTests
{
    [Fact]
    public void ReportStageStart_WritesCorrectFormat()
    {
        using var writer = new StringWriter();
        var reporter = new ConsoleProgressReporter(writer);

        reporter.ReportStageStart("2", "Lexing");

        Assert.Equal($"Stage 2 - Lexing{Environment.NewLine}", writer.ToString());
    }

    [Fact]
    public void ReportStageComplete_WritesDetailsAndElapsed()
    {
        using var writer = new StringWriter();
        var reporter = new ConsoleProgressReporter(writer);
        var elapsed = TimeSpan.FromSeconds(1.234);
        var details = new List<string> { "100 tokens", "5 files" };

        reporter.ReportStageComplete("2", elapsed, details);

        var expected =
            $"    100 tokens{Environment.NewLine}" +
            $"    5 files{Environment.NewLine}" +
            $"    Took 1.23s{Environment.NewLine}" +
            Environment.NewLine;

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [InlineData(true, 0, 0, 1.5, "Build succeeded  0 error(s), 0 warning(s)  Total: 1.50s")]
    [InlineData(false, 3, 1, 2.34, "Build failed  3 error(s), 1 warning(s)  Total: 2.34s")]
    public void ReportBuildSummary_WritesCorrectFormat(bool succeeded, int errorCount, int warningCount, double seconds, string expected)
    {
        using var writer = new StringWriter();
        var reporter = new ConsoleProgressReporter(writer);
        var totalElapsed = TimeSpan.FromSeconds(seconds);

        reporter.ReportBuildSummary(succeeded, errorCount, warningCount, totalElapsed);

        Assert.Equal(
            expected + Environment.NewLine,
            writer.ToString());
    }
}
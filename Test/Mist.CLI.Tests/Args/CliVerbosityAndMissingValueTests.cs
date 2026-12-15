using Mist.CLI.Args;
using Mist.Common.Diagnostics;

namespace Mist.CLI.Tests.Args;

// The contract is book/src/tooling/cli-usage.md: --verbose/-v and --quiet/-q are mutually
// exclusive, and --backend, --output and --bin each take a value. No test names a project folder,
// so the parser resolves the current directory and never asks the file system about a path.
[Trait("Tier", "1")]
public sealed class CliVerbosityAndMissingValueTests
{
    [Theory]
    [InlineData("--verbose", "--quiet")]
    [InlineData("-v", "-q")]
    [InlineData("--verbose", "-q")]
    [InlineData("-v", "--quiet")]
    [InlineData("-q", "--verbose")]
    public void VerboseAndQuietTogetherAreRefusedInAnySpelling(string first, string second)
    {
        var result = CliArgumentParser.Parse(["build", first, second]);

        Assert.Null(result.Arguments);
        var error = Assert.Single(result.Errors);
        Assert.Same(CommandDiagnostics.ConflictingVerbosity, error.Descriptor);
        Assert.Empty(error.Arguments);
    }

    [Theory]
    [InlineData("--verbose", true, false)]
    [InlineData("-v", true, false)]
    [InlineData("--quiet", false, true)]
    [InlineData("-q", false, true)]
    public void EitherVerbosityFlagAloneIsAccepted(string flag, bool verbose, bool quiet)
    {
        var result = CliArgumentParser.Parse(["build", flag]);

        Assert.Empty(result.Errors);
        Assert.Equal(verbose, result.Arguments!.Verbose);
        Assert.Equal(quiet, result.Arguments.Quiet);
    }

    [Theory]
    [InlineData("--backend")]
    [InlineData("--output")]
    [InlineData("--bin")]
    public void FlagWithoutValueAtEndOfInputNamesThatFlag(string flag)
    {
        var result = CliArgumentParser.Parse(["build", "--quiet", flag]);

        Assert.Null(result.Arguments);
        var error = Assert.Single(result.Errors);
        Assert.Same(CommandDiagnostics.MissingFlagValue, error.Descriptor);
        Assert.Equal(flag, Assert.IsType<NameValue>(Assert.Single(error.Arguments)).Name);
    }

    [Theory]
    [InlineData("--backend")]
    [InlineData("--output")]
    [InlineData("--bin")]
    public void ConsumedValueIsNotReadAsAPositional(string flag)
    {
        var result = CliArgumentParser.Parse([flag, "dist", "build"]);

        Assert.Empty(result.Errors);
        var arguments = result.Arguments!;
        Assert.Equal(CliCommand.Build, arguments.Command);
        Assert.Equal(Directory.GetCurrentDirectory(), arguments.ProjectFolder);
        var consumed = flag switch
        {
            "--backend" => arguments.BackendId,
            "--output" => arguments.OutputDirectory,
            _ => arguments.BinDirectory,
        };
        Assert.Equal("dist", consumed);
    }
}
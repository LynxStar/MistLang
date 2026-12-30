using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

public sealed class RestoreCommandInProcessTests
{
    private const string TargetFramework = "net10.0";

    private static (int ExitCode, string Output, string ErrorOutput) Restore(
        ImmutableArray<NuGetPackageReference> packages,
        ImmutableArray<FrameworkReference> frameworkReferences)
    {
        var configuration = new ProjectConfiguration("Probe", "Probe", [], Packages: packages, FrameworkReferences: frameworkReferences);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = DependencyRestore.Run(configuration, output, error);

        return (exitCode, output.ToString(), error.ToString());
    }

    private static string[] Lines(string text)
    {
        return text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0)]
    [InlineData(1)]
    public void ReportIncludesRestoredSiblingAndAnyFailure(int failures)
    {
        var packages = new PackageResolutionResult(["Json.dll"], [new ResolvedPackageInfo("Newtonsoft.Json", "13.0.3", "net6.0", 1)], failures);
        var error = DiagnosticFixtures.Occurrence("MIST0036", DiagnosticSeverity.Error, PipelineStage.Driver, "Missing", default, "", null);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        var exit = DependencyRestore.Report(packages, new FrameworkResolutionResult([], [], 0),
            failures == 0 ? [] : [error], TargetFramework, output, errors);

        Assert.Equal(failures, exit);
        Assert.Equal(["Restored Newtonsoft.Json 13.0.3 (net6.0)", $"1 succeeded, {failures} failed"], Lines(output.ToString()));
        Assert.Equal(failures == 0 ? "" : $"error MIST0036: Missing{Environment.NewLine}", errors.ToString());
    }

    [Theory]
    [Trait("Tier", "4")]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void RestoreCommandReportsTheResolvedPackageEvenWithAnInvalidSibling(bool invalidSibling, int failures)
    {
        var json = new NuGetPackageReference("Newtonsoft.Json", "13.0.3");

        var (exitCode, output, errorOutput) = Restore(
            invalidSibling ? [json, new NuGetPackageReference("NonExistentPkg", "bad-version")] : [json], []);

        Assert.Equal(failures, exitCode);
        Assert.Equal(["Restored Newtonsoft.Json 13.0.3 (net6.0)", $"1 succeeded, {failures} failed"], Lines(output));
        if(invalidSibling)
        {
            Assert.StartsWith("error MIST0036: Package 'NonExistentPkg'", Assert.Single(Lines(errorOutput)));
        }
        else
        {
            Assert.Empty(errorOutput);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RestoreFailure_InvalidVersion_ExitNonZero_MistPkg002()
    {
        var (exitCode, output, errorOutput) = Restore(
            [new NuGetPackageReference("BadPkg", "invalid-version-string")],
            ImmutableArray<FrameworkReference>.Empty);

        Assert.Equal(1, exitCode);
        Assert.Contains("0 succeeded, 1 failed", output);
        Assert.StartsWith("error MIST0036: Package 'BadPkg'", errorOutput);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void RestoreFailure_DependenciesSharingAnIdAndAnUnknownFramework_EachReportedOnce()
    {
        var (exitCode, output, errorOutput) = Restore(
            [new NuGetPackageReference("BadA", "not-valid"), new NuGetPackageReference("BadB", "also-not-valid")],
            [new FrameworkReference("Not.A.Framework")]);

        Assert.Equal(1, exitCode);
        Assert.Equal(["0 succeeded, 3 failed"], Lines(output));
        var errors = Lines(errorOutput);
        Assert.Equal(3, errors.Length);
        Assert.StartsWith("error MIST0036: Package 'BadA'", errors[0]);
        Assert.StartsWith("error MIST0036: Package 'BadB'", errors[1]);
        Assert.StartsWith("error MIST0035: Framework reference 'Not.A.Framework'", errors[2]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void Report_WritesDetailNotesAndSummaryToOutput_AndDiagnosticsToError()
    {
        var packages = new PackageResolutionResult(
            [],
            [new ResolvedPackageInfo("Analyzers", "1.0.0", "", 0), new ResolvedPackageInfo("Lib", "2.0.0", "net8.0", 1)],
            FailureCount: 1);
        var frameworks = new FrameworkResolutionResult([], [new ResolvedFrameworkInfo("Microsoft.AspNetCore.App", "10.0.0")], FailureCount: 0);
        var failure = DiagnosticFixtures.Occurrence("TEST_PKG_001", DiagnosticSeverity.Error, PipelineStage.Driver, "Package 'Old' does not support net10.0.", default, "", null);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = DependencyRestore.Report(packages, frameworks, [failure], TargetFramework, output, error);

        Assert.Equal(1, exitCode);
        Assert.Equal(
            [
                "Restored Analyzers 1.0.0 ()",
                "Restored Lib 2.0.0 (net8.0)",
                "Resolved Microsoft.AspNetCore.App 10.0.0",
                "Analyzers contributed no assemblies for net10.0",
                "3 succeeded, 1 failed",
            ],
            Lines(output.ToString()));
        Assert.Equal(["error TEST_PKG_001: Package 'Old' does not support net10.0."], Lines(error.ToString()));
    }

    [Fact]
    [Trait("Tier", "3")]
    public void References_AreReportedByKind_AndOnlyACSharpProjectIsRestored()
    {
        var root = Path.Combine(Path.GetTempPath(), "mist-restore-refs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bridge = Touch(root, "Bridge", "Bridge.csproj");
            var widgets = Touch(root, "libs", "Widgets.dll");
            _ = Touch(root, "App", "mist.toml");
            var restored = new List<string>();
            using var output = new StringWriter();

            var errors = DependencyRestore.RestoreReferences(
                Path.Combine(root, "App"),
                [new ProjectReference("Bridge", bridge, ReferenceKind.CSharpProject), new ProjectReference("Widgets", widgets, ReferenceKind.Assembly)],
                output,
                (project, directory) =>
                {
                    restored.Add(project);
                    Assert.Equal(Path.GetDirectoryName(project), directory);
                    return (0, "", "");
                });

            Assert.Empty(errors);
            Assert.Equal([bridge], restored);
            Assert.Equal([$"Reference Bridge: C# project {bridge}", $"Reference Widgets: assembly {widgets}"], Lines(output.ToString()));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Tier", "3")]
    public void AFailedCSharpRestore_IsAnErrorNamingTheReference()
    {
        var root = Path.Combine(Path.GetTempPath(), "mist-restore-refs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var bridge = Touch(root, "Bridge", "Bridge.csproj");
            _ = Touch(root, "App", "mist.toml");
            using var output = new StringWriter();

            var errors = DependencyRestore.RestoreReferences(
                Path.Combine(root, "App"),
                [new ProjectReference("Bridge", bridge, ReferenceKind.CSharpProject)],
                output,
                (_, _) => (1, "Bridge.csproj : error NU1101: Unable to find package Nope.", ""));

            Assert.Equal(
                [$"error: dotnet restore of '{bridge}' for reference 'Bridge' failed: Bridge.csproj : error NU1101: Unable to find package Nope."],
                errors);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string Touch(string root, string directory, string file)
    {
        var path = Path.Combine(root, directory, file);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, file == "mist.toml" ? "name = \"App\"" : "");
        return path;
    }
}
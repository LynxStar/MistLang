using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

public sealed class ResolutionProgressTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, false, false, "Skip")]
    [InlineData(false, false, true, "Skip")]
    [InlineData(true, false, false, "Quiet")]
    [InlineData(true, false, true, "Verbose")]
    [InlineData(false, true, false, "Quiet")]
    [InlineData(false, true, true, "Verbose")]
    [InlineData(true, true, false, "Quiet")]
    [InlineData(true, true, true, "Verbose")]
    public void OnlyVerboseDependencyBuildsAnnounceResolution(bool packages, bool frameworks, bool verbose, string expected)
    {
        Assert.Equal(expected, ResolutionProgress.Stage(packages, frameworks, verbose).ToString());
    }

    [Fact]
    [Trait("Tier", "1")]
    public void DetailsListPackagesThenFrameworksThenNotesTimingAndTotals()
    {
        var packages = new PackageResolutionResult(["Json.dll"],
            [new ResolvedPackageInfo("Newtonsoft.Json", "13.0.3", "net6.0", 1), new ResolvedPackageInfo("Tools", "1.0.0", "", 0)], 1);
        var frameworks = new FrameworkResolutionResult([], [new ResolvedFrameworkInfo("Microsoft.AspNetCore.App", "10.0.1")], 2);

        var details = ResolutionProgress.Details(packages, frameworks, "net10.0", TimeSpan.FromMilliseconds(12.9));

        Assert.Equal([
            "Restored Newtonsoft.Json 13.0.3 (net6.0)",
            "Restored Tools 1.0.0 ()",
            "Resolved Microsoft.AspNetCore.App 10.0.1",
            "Tools contributed no assemblies for net10.0",
            "12 ms",
            "3 succeeded, 3 failed",
        ], details);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void InvalidVersionFailsBeforeRestore()
    {
        var bag = new DiagnosticBag();
        var result = PackageResolver.ResolveValidated([new NuGetPackageReference("BadPkg", "not-valid")], bag,
            () => Assert.Fail("Unexpected restore"), _ => throw new InvalidOperationException());

        Assert.Equal(1, result.FailureCount);
        Assert.Empty(result.Resolved);
        var error = Assert.Single(bag.Admitted);
        Assert.Equal(("MIST0036", DiagnosticSeverity.Error), (error.Number.Value, error.Severity));
        Assert.Contains("BadPkg", error.Message);
        Assert.Contains("not-valid", error.Message);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void EachResolutionDeliversItsOwnErrorOnceAndKeepsItInTheResult()
    {
        var listener = new Listener();
        for(var i = 0; i < 2; i++)
        {
            var resolution = new ResolutionDiagnostics(0, listener);
            PackageDiagnosticFacts.InvalidVersion(new NuGetPackageReference("BadPkg", "not-valid"), resolution.Reported);
            resolution.Deliver();
            resolution.Deliver();
            var result = resolution.JoinInto(new CompilerResult(false, null, []));

            Assert.Equal(i + 1, listener.Received.Count);
            Assert.Same(listener.Received[i], Assert.Single(result.Diagnostics));
            Assert.Equal("MIST0036", listener.Received[i].Number.Value);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void WithoutAListenerTheFailureStillReachesTheResult()
    {
        var resolution = new ResolutionDiagnostics(0, null);
        PackageDiagnosticFacts.InvalidVersion(new NuGetPackageReference("BadPkg", "not-valid"), resolution.Reported);

        resolution.Deliver();
        var result = resolution.JoinInto(new CompilerResult(false, null, []));

        Assert.Equal("MIST0036", Assert.Single(result.Diagnostics).Number.Value);
    }

    private sealed class Listener : IResolutionDiagnosticListener
    {
        public List<Diagnostic> Received { get; } = [];

        public void Receive(Diagnostic diagnostic)
        {
            Received.Add(diagnostic);
        }
    }
}
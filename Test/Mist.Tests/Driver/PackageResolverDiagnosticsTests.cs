using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

public sealed class PackageResolverDiagnosticsTests
{
    private const string TargetFramework = "net10.0";

    [Trait("Tier", "2")]
    [Fact]
    public void EmptyPackages_ReturnsEmptyResultWithZeroFailures()
    {
        var diagnostics = new DiagnosticBag();

        var result = PackageResolver.ResolvePackages(
            ImmutableArray<NuGetPackageReference>.Empty,
            TargetFramework,
            diagnostics);

        Assert.Empty(result.AssemblyPaths);
        Assert.Empty(result.Resolved);
        Assert.Equal(0, result.FailureCount);
        Assert.False(diagnostics.HasErrors);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void DefaultPackages_ReturnsEmptyResultWithZeroFailures()
    {
        var diagnostics = new DiagnosticBag();

        var result = PackageResolver.ResolvePackages(
            default,
            TargetFramework,
            diagnostics);

        Assert.Empty(result.AssemblyPaths);
        Assert.Empty(result.Resolved);
        Assert.Equal(0, result.FailureCount);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Trait("Tier", "2")]
    [Fact]
    public void InvalidVersionString_EmitsSingleMistPkg002AndCountsFailure()
    {
        var diagnostics = new DiagnosticBag();

        var result = PackageResolver.ResolvePackages(
            [new NuGetPackageReference("SomePackage", "not-a-valid-version")],
            TargetFramework,
            diagnostics);

        var diag = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0036", diag.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains("SomePackage", diag.Message);

        Assert.Equal(1, result.FailureCount);
        Assert.Empty(result.Resolved);
        Assert.Empty(result.AssemblyPaths);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void MultipleFailingPackages_EmitOneIndependentDiagnosticEach()
    {
        var diagnostics = new DiagnosticBag();

        var result = PackageResolver.ResolvePackages(
            [
                new NuGetPackageReference("FirstBad", "totally-bogus"),
                new NuGetPackageReference("SecondBad", "also-bogus"),
            ],
            TargetFramework,
            diagnostics);

        var diags = diagnostics.ToImmutableArray();
        Assert.Equal(2, diags.Length);
        Assert.All(diags, d => Assert.Equal("MIST0036", d.Number.Value));
        Assert.Contains(diags, d => d.Message.Contains("FirstBad", StringComparison.Ordinal));
        Assert.Contains(diags, d => d.Message.Contains("SecondBad", StringComparison.Ordinal));

        Assert.Equal(2, result.FailureCount);
        Assert.Empty(result.Resolved);
    }

    [Trait("Tier", "1")]
    [Fact]
    public void FailingPackageDoesNotPreventSiblingResolution()
    {
        var diagnostics = new DiagnosticBag();
        var good = new NuGetPackageReference("Newtonsoft.Json", "13.0.3");

        var result = PackageResolver.ResolveValidated([new NuGetPackageReference("BadPackage", "not-a-version"), good],
            diagnostics, null, valid =>
            {
                Assert.Equal(good, Assert.Single(valid));
                return new PackageResolutionResult(["Json.dll"], [new ResolvedPackageInfo(good.Name, good.Version, TargetFramework, 1)], 0);
            });

        var error = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0036", error.Number.Value);
        Assert.Contains("BadPackage", error.Message);
        Assert.Equal(1, result.FailureCount);
        var resolved = Assert.Single(result.Resolved);
        Assert.Equal(good.Name, resolved.Name);
        Assert.Equal(1, resolved.AssemblyCount);
        Assert.Equal("Json.dll", Assert.Single(result.AssemblyPaths));
    }
}
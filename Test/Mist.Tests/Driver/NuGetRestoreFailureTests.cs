using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

public sealed class NuGetRestoreFailureTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void TheAdapterReadsOnlyProtocolSeverityAndProviderCode()
    {
        const string first = "/work/restore.csproj : warning NU1901: arbitrary upstream wording";
        const string second = "error NU1102: another package name need not appear";

        var entries = NuGetRestoreFailure.Parse(first, second);

        Assert.Collection(entries,
            entry =>
            {
                Assert.Equal(new ProviderCode("nuget", "NU1901", DiagnosticSeverity.Warning), entry.Code);
                Assert.Equal(first, entry.Message);
            },
            entry =>
            {
                Assert.Equal(new ProviderCode("nuget", "NU1102", DiagnosticSeverity.Error), entry.Code);
                Assert.Equal(second, entry.Message);
            });
        Assert.Empty(NuGetRestoreFailure.Parse("prose mentions NU1101 and a package", ""));
    }

    [Theory]
    [InlineData("NU1101")]
    [InlineData("NU1102")]
    [InlineData("NU1103")]
    [Trait("Tier", "2")]
    public void AMissingPackageCodeCarriesItsNativeFactsWithoutAttributingFromProse(string code)
    {
        var diagnostics = new DiagnosticBag();
        var packages = new[] { new NuGetPackageReference("First", "1.0.0"), new NuGetPackageReference("Second", "2.0.0") };
        var raw = $"error {code}: only First appears here";

        var result = NuGetRestoreFailure.Report([.. packages], raw, "", diagnostics);

        Assert.Equal(2, result.FailureCount);
        Assert.Equal(2, diagnostics.Admitted.Count);
        for(var i = 0; i < packages.Length; i++)
        {
            var finding = diagnostics.Admitted[i];
            Assert.Same(CommonDiagnostics.PackageNotFound, finding.Descriptor);
            Assert.Equal(new ProviderCode("nuget", code, DiagnosticSeverity.Error), finding.Native);
            var package = Assert.IsType<OptionalValue>(finding.Arguments[0]);
            Assert.Equal(packages[i].Name, Assert.IsType<NameValue>(package.Value).Name);
            Assert.Equal(raw, Assert.IsType<TextValue>(finding.Arguments[^1]).Text);
            Assert.Equal($"Package '{packages[i].Name}' version '{packages[i].Version}' was not found on any configured NuGet feed. Searched: https://api.nuget.org/v3/index.json.", finding.Message);
        }
    }

    [Theory]
    [InlineData("error NU9999: network timeout connection", "error NU9999: network timeout connection", "NU9999")]
    [InlineData("network timeout connection", "network timeout connection", null)]
    [Trait("Tier", "2")]
    public void ASourceFailureIsClassifiedByItsCodeAndOtherwiseKeepsTheRawExcerpt(string raw, string message, string? code)
    {
        var diagnostics = new DiagnosticBag();

        var result = NuGetRestoreFailure.Report([new NuGetPackageReference("A", "1.0.0")], "", raw, diagnostics);

        Assert.Equal(1, result.FailureCount);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Equal(message, finding.Message);
        Assert.Equal(raw, Assert.IsType<TextValue>(finding.Arguments[^1]).Text);
        Assert.Equal(code is null ? null : new ProviderCode("nuget", code, DiagnosticSeverity.Error), finding.Native);
    }

    [Theory]
    [InlineData("", "error NU1301: opaque", false, "error NU1301: opaque", "NU1301")]
    [InlineData("error NU1301: opaque", "error NU1301: second feed", false, "error NU1301: opaque", "NU1301")]
    [InlineData("", "Restore timed out after 120 seconds.", true, "Restore timed out after 120 seconds.", null)]
    [InlineData("error NU1301: opaque", "Restore timed out after 120 seconds.", true, "Restore timed out after 120 seconds.", null)]
    [InlineData("error NU1301: opaque", "", true, "Restore timed out.", null)]
    [Trait("Tier", "2")]
    public void AFeedErrorOrTimeoutNamesEachAffectedRequest(
        string stdout, string stderr, bool timedOut, string raw, string? nativeCode)
    {
        var diagnostics = new DiagnosticBag();
        var packages = new[] { new NuGetPackageReference("A", "1.0.0"), new NuGetPackageReference("B", "2.0.0") };

        var result = NuGetRestoreFailure.Report([.. packages], stdout, stderr, diagnostics, timedOut);

        Assert.Equal(2, result.FailureCount);
        Assert.Empty(result.Resolved);
        Assert.Empty(result.AssemblyPaths);
        Assert.Equal(2, diagnostics.Admitted.Count);
        var reason = nativeCode is null ? raw : $"Connection or network failure while restoring packages: {raw}";
        for(var i = 0; i < packages.Length; i++)
        {
            var package = packages[i];
            var finding = diagnostics.Admitted[i];
            Assert.Equal("MIST0037", finding.Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, finding.Severity);
            Assert.Equal(nativeCode is null ? null : new ProviderCode("nuget", nativeCode, DiagnosticSeverity.Error), finding.Native);
            Assert.Equal(new OptionalValue(SlotKind.Name, new NameValue(package.Name)), finding.Arguments[^3]);
            Assert.Equal(new OptionalValue(SlotKind.Name, new NameValue(package.Version)), finding.Arguments[^2]);
            Assert.Equal(new TextValue(raw), finding.Arguments[^1]);
            Assert.Equal($"Package '{package.Name}' version '{package.Version}': {reason}", finding.Message);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void FeedErrorsAreCoalescedWithoutDroppingOtherNuGetErrors()
    {
        const string missing = "error NU1101: Unable to find package A.";
        const string network = "error NU1301: opaque";
        const string incompatible = "error NU1202: Package B is not compatible.";
        var diagnostics = new DiagnosticBag();

        var result = NuGetRestoreFailure.Report(
            [new("A", "1.0.0"), new("B", "2.0.0")], missing,
            $"{network}\n{incompatible}\nerror NU1301: second feed", diagnostics);

        Assert.Equal(2, result.FailureCount);
        Assert.Equal(
            [("MIST0036", "NU1101", missing), ("MIST0036", "NU1101", missing),
                ("MIST0037", "NU1301", network), ("MIST0037", "NU1301", network),
                ("MIST0037", "NU1202", incompatible)],
            diagnostics.Admitted.Select(finding => (
                finding.Number.Value, finding.Native?.Code, Assert.IsType<TextValue>(finding.Arguments[^1]).Text)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnclassifiedToolFailureIsReportedOnceForTheBatch()
    {
        const string error = "error MSB1009: Project file does not exist.";
        var diagnostics = new DiagnosticBag();

        var result = NuGetRestoreFailure.Report([new("A", "1.0.0"), new("B", "2.0.0")], "", error, diagnostics);

        Assert.Equal(2, result.FailureCount);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0037", finding.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, finding.Severity);
        Assert.Null(finding.Native);
        Assert.Equal(error, finding.Message);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void NoOutputKeepsTheExistingPerPackageFallback()
    {
        var diagnostics = new DiagnosticBag();

        var result = NuGetRestoreFailure.Report([new NuGetPackageReference("A", "1.0.0")], "", "", diagnostics);

        Assert.Equal(1, result.FailureCount);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(CommonDiagnostics.PackageNotFound, finding.Descriptor);
        Assert.Null(finding.Native);
        Assert.Equal("Package 'A' version '1.0.0' was not found on any configured NuGet feed. Searched: https://api.nuget.org/v3/index.json.", finding.Message);
    }
    [Fact]
    [Trait("Tier", "2")]
    public void AnExpectedLaunchFailureHasAWrapperAndItsOperationContext()
    {
        var diagnostics = new DiagnosticBag();

        var outcome = NuGetRestoreFailure.Invoke(
            () => throw new System.ComponentModel.Win32Exception("missing tool"), "/work/restore.csproj", diagnostics);

        Assert.Null(outcome);
        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(CommonDiagnostics.PackageNetworkError, finding.Descriptor);
        Assert.Equal("missing tool", finding.Message);
        var frame = Assert.IsType<OperationFrame>(Assert.Single(finding.Frames));
        Assert.Equal("/work/restore.csproj", frame.Project);
        Assert.Empty(frame.ReferenceChain);
    }

}
using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

public sealed class FrameworkReferenceResolverTests
{
    private const string TargetFramework = "net10.0";
    private const string AspNetCore = "Microsoft.AspNetCore.App";

    [Trait("Tier", "2")]
    [Fact]
    public void EmptyFrameworks_ReturnsEmptyResultWithZeroFailures()
    {
        var diagnostics = new DiagnosticBag();

        var result = FrameworkReferenceResolver.Resolve(
            ImmutableArray<FrameworkReference>.Empty,
            TargetFramework,
            diagnostics);

        Assert.Empty(result.AssemblyPaths);
        Assert.Empty(result.Resolved);
        Assert.Equal(0, result.FailureCount);
        Assert.False(diagnostics.HasErrors);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void DefaultFrameworks_ReturnsEmptyResultWithZeroFailures()
    {
        var diagnostics = new DiagnosticBag();

        var result = FrameworkReferenceResolver.Resolve(
            default,
            TargetFramework,
            diagnostics);

        Assert.Empty(result.AssemblyPaths);
        Assert.Empty(result.Resolved);
        Assert.Equal(0, result.FailureCount);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Trait("Tier", "4")]
    [Theory]
    [InlineData(TargetFramework, 10)]
    [InlineData("net5.0", 5)]
    public void AspNetCore_ResolvesWhenInstalled_ElseEmitsMistFwref001(string target, int major)
    {
        var diagnostics = new DiagnosticBag();
        var result = FrameworkReferenceResolver.Resolve([new FrameworkReference(AspNetCore)], target, diagnostics);
        var root = SdkDiscovery.FindDotnetRoot();
        var pack = root is null ? null : Path.Combine(root, "packs", $"{AspNetCore}.Ref");
        var installed = pack is not null && Directory.Exists(pack)
            && Directory.EnumerateFiles(pack, "Microsoft.AspNetCore.Http.dll", SearchOption.AllDirectories)
                .Any(path => Path.GetFileName(Path.GetDirectoryName(path)) == target);
        if(installed || !result.Resolved.IsEmpty)
        {
            Assert.Empty(diagnostics.Admitted);
            Assert.Equal(0, result.FailureCount);
            var info = Assert.Single(result.Resolved);
            Assert.Equal(AspNetCore, info.Name);
            Assert.Equal(major, Version.Parse(info.Version).Major);
            Assert.NotNull(pack);
            Assert.NotEmpty(result.AssemblyPaths);
            Assert.All(result.AssemblyPaths, path =>
            {
                Assert.True(File.Exists(path), path);
                Assert.EndsWith(".dll", path);
                Assert.Equal(Path.Combine(pack, info.Version, "ref", target), Path.GetDirectoryName(path));
            });
        }
        else
        {
            Assert.Empty(result.Resolved);
            Assert.Empty(result.AssemblyPaths);
            Assert.Equal(1, result.FailureCount);
            AssertMissing(diagnostics, target);
        }
    }

    [Trait("Tier", "1")]
    [Fact]
    public void HighestMatchingVersionWithAssembliesWins()
    {
        var result = FrameworkReferenceResolver.SelectPack([
            new("invalid", _ => throw new InvalidOperationException()),
            new("11.0.0", _ => throw new InvalidOperationException()),
            new("10.0.2", _ => ["old.dll"]),
            new("10.0.10", target => target == TargetFramework ? ["first.dll", "second.dll"] : []),
            new("10.0.13", _ => []),
            new("10.0.3", _ => ["other.dll"]),
        ], TargetFramework);

        var selected = Assert.NotNull(result);
        Assert.Equal("10.0.10", selected.Version);
        Assert.Equal<string>(["first.dll", "second.dll"], selected.Assemblies);
    }

    [Trait("Tier", "1")]
    [Fact]
    public void MissingTargetDirectoryReportsThePackAndTarget()
    {
        var diagnostics = new DiagnosticBag();
        var result = FrameworkReferenceResolver.Resolve([new FrameworkReference(AspNetCore)], "net5.0", diagnostics,
            _ => [new("5.0.1", target => target == TargetFramework ? ["other.dll"] : [])], () => null);

        Assert.Empty(result.Resolved);
        Assert.Empty(result.AssemblyPaths);
        Assert.Equal(1, result.FailureCount);
        AssertMissing(diagnostics, "net5.0");
    }

    private static void AssertMissing(DiagnosticBag diagnostics, string target)
    {
        var diag = Assert.Single(diagnostics.Admitted);
        Assert.Equal("MIST0034", diag.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains($"{AspNetCore}.Ref", diag.Message);
        Assert.Contains(target, diag.Message);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void UnknownFrameworkName_EmitsSingleMistFwref002()
    {
        const string unknown = "Totally.Unknown.Framework";
        var diagnostics = new DiagnosticBag();

        var result = FrameworkReferenceResolver.Resolve(
            [new FrameworkReference(unknown)],
            TargetFramework,
            diagnostics);

        Assert.Empty(result.Resolved);
        Assert.Empty(result.AssemblyPaths);
        Assert.Equal(1, result.FailureCount);

        var diag = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0035", diag.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains(unknown, diag.Message);
    }

    [Trait("Tier", "2")]
    [Fact]
    public void ThePublicResolverForwardsEveryFrameworkInOrder()
    {
        var diagnostics = new DiagnosticBag();
        var result = FrameworkReferenceResolver.Resolve(
            [new FrameworkReference("Unknown.First"), new FrameworkReference("Unknown.Second")],
            TargetFramework, diagnostics);

        Assert.Equal(2, result.FailureCount);
        var errors = diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0035", "MIST0035"], errors.Select(error => error.Number.Value));
        Assert.Contains("Unknown.First", errors[0].Message);
        Assert.Contains("Unknown.Second", errors[1].Message);
    }

    [Trait("Tier", "1")]
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnknownNameDoesNotPreventTheNextFramework(bool installed)
    {
        const string unknown = "Totally.Unknown.Framework";
        var diagnostics = new DiagnosticBag();
        var result = FrameworkReferenceResolver.Resolve([new FrameworkReference(unknown), new FrameworkReference(AspNetCore)],
            "net5.0", diagnostics, name =>
            {
                Assert.Equal(AspNetCore, name);
                return installed ? [new("5.0.1", _ => ["web.dll"])] : [];
            }, () => "sdk");

        var errors = diagnostics.ToImmutableArray();
        Assert.Equal(installed ? 1 : 2, result.FailureCount);
        Assert.Equal(result.FailureCount, errors.Length);
        Assert.Equal("MIST0035", errors[0].Number.Value);
        Assert.Contains(unknown, errors[0].Message);
        if(installed)
        {
            Assert.Equal(new ResolvedFrameworkInfo(AspNetCore, "5.0.1"), Assert.Single(result.Resolved));
            Assert.Equal("web.dll", Assert.Single(result.AssemblyPaths));
        }
        else
        {
            Assert.Empty(result.Resolved);
            Assert.Empty(result.AssemblyPaths);
            Assert.Equal("MIST0034", errors[1].Number.Value);
            Assert.Contains(Path.Combine("sdk", "packs", $"{AspNetCore}.Ref"), errors[1].Message);
        }
    }
}
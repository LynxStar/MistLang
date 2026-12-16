using System.Collections.Immutable;
using System.Text.Json;
using Mist.Backends.CSharpTranspiler;
using Mist.Common.Diagnostics;

namespace Mist.Tests.Backend;

[Trait("Tier", "4")]
public sealed class CSharpCompilationDriverRuntimeConfigTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "mist-runtimeconfig-" + Guid.NewGuid().ToString("N"));

    public CSharpCompilationDriverRuntimeConfigTests()
    {
        _ = Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if(Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AProgramWithNoAspNetCoreReferenceNamesOnlyTheRunningNetCoreRuntime()
    {
        var (tfm, frameworks) = CompileAndReadRuntimeConfig([]);

        Assert.Equal(RunningTfm, tfm);
        Assert.Equal(["Microsoft.NETCore.App"], frameworks.Select(framework => framework.Name));
        Assert.All(frameworks, framework => Assert.Equal(RunningVersion, ReleaseVersion(framework.Version)));
    }

    [Fact]
    public void AnAspNetCorePackReferenceAddsTheAspNetCoreFrameworkBesideTheNetCoreRuntime()
    {
        var pack = Path.Combine(root, "packs", "Microsoft.AspNetCore.App.Ref", "10.0.0", "ref", "net10.0");
        var reference = Path.Combine(pack, "Microsoft.AspNetCore.Http.Abstractions.dll");
        _ = Directory.CreateDirectory(pack);
        File.WriteAllBytes(reference, FacadeEmitter.Emit(
            "Microsoft.AspNetCore.Http.Abstractions", "System.Runtime", new Version(10, 0, 0, 0), []).AsSpan());

        var (tfm, frameworks) = CompileAndReadRuntimeConfig([reference]);

        Assert.Equal(RunningTfm, tfm);
        Assert.Equal(
            ["Microsoft.AspNetCore.App", "Microsoft.NETCore.App"],
            frameworks.Select(framework => framework.Name).Order(StringComparer.Ordinal));
        Assert.All(frameworks, framework => Assert.Equal(RunningVersion, ReleaseVersion(framework.Version)));
    }

    private static string RunningTfm => $"net{Environment.Version.Major}.{Environment.Version.Minor}";

    private static string RunningVersion => Environment.Version.ToString(3);

    private static string ReleaseVersion(string version)
    {
        return version.Split('-')[0];
    }

    private (string Tfm, List<(string Name, string Version)> Frameworks) CompileAndReadRuntimeConfig(
        ImmutableArray<string> referencePaths)
    {
        var project = Path.Combine(root, "out");
        _ = Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "Program.cs"), "public static class Program { public static void Main() { } }");
        var bin = Path.Combine(root, "bin");
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        var result = CSharpCompilationDriver.Compile(project, bin, "App", diagnostics, additionalReferencePaths: referencePaths);

        Assert.True(result.Succeeded, string.Join(Environment.NewLine, result.Diagnostics));
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(bin, "App.runtimeconfig.json")));
        var options = document.RootElement.GetProperty("runtimeOptions");
        var frameworks = options.TryGetProperty("frameworks", out var many) ? many.EnumerateArray().ToList() : [];
        if(options.TryGetProperty("framework", out var single))
        {
            frameworks.Add(single);
        }

        return (
            options.GetProperty("tfm").GetString()!,
            [.. frameworks.Select(framework => (framework.GetProperty("name").GetString()!, framework.GetProperty("version").GetString()!))]);
    }
}
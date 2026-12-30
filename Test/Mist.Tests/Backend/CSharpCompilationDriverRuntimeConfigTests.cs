using System.Text.Json;
using Mist.Backends.CSharpTranspiler;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class CSharpCompilationDriverRuntimeConfigTests
{
    [Fact]
    public void OneFrameworkUsesTheRuntimeMajorAndMinorWithPatchZero()
    {
        var json = RuntimeConfigEmitter.Emit(["Microsoft.NETCore.App"], new Version(10, 0, 16));

        using var document = JsonDocument.Parse(json);
        var options = document.RootElement.GetProperty("runtimeOptions");
        var framework = options.GetProperty("framework");
        Assert.Equal("net10.0", options.GetProperty("tfm").GetString());
        Assert.False(options.TryGetProperty("frameworks", out _));
        Assert.Equal("Microsoft.NETCore.App", framework.GetProperty("name").GetString());
        Assert.Equal("10.0.0", framework.GetProperty("version").GetString());
    }

    [Fact]
    public void TwoFrameworksBothUseTheRuntimeMajorAndMinorWithPatchZero()
    {
        var json = RuntimeConfigEmitter.Emit(["Microsoft.NETCore.App", "Microsoft.AspNetCore.App"], new Version(11, 2, 7));

        using var document = JsonDocument.Parse(json);
        var options = document.RootElement.GetProperty("runtimeOptions");
        var frameworks = options.GetProperty("frameworks").EnumerateArray().ToArray();
        Assert.Equal("net11.2", options.GetProperty("tfm").GetString());
        Assert.False(options.TryGetProperty("framework", out _));
        Assert.Equal(["Microsoft.NETCore.App", "Microsoft.AspNetCore.App"], frameworks.Select(framework => framework.GetProperty("name").GetString()));
        Assert.All(frameworks, framework => Assert.Equal("11.2.0", framework.GetProperty("version").GetString()));
    }
}
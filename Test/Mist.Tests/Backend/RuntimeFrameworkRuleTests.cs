using Mist.Backends.CSharpTranspiler;
using Mist.Driver.Contracts;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class RuntimeFrameworkRuleTests
{
    [Fact]
    public void TheSingleFrameworkFormNamesOneFramework()
    {
        const string json = """{ "runtimeOptions": { "tfm": "net10.0", "framework": { "name": "Microsoft.NETCore.App", "version": "10.0.0" } } }""";

        Assert.Equal(["Microsoft.NETCore.App"], RuntimeFrameworkRule.Frameworks(json).AsEnumerable());
    }

    [Fact]
    public void TheFrameworksArrayNamesEveryFramework()
    {
        const string json = """
            {
              // written by the SDK
              "runtimeOptions": {
                "frameworks": [
                  { "name": "Microsoft.NETCore.App", "version": "10.0.0" },
                  { "name": "Microsoft.AspNetCore.App", "version": "10.0.0" },
                ]
              }
            }
            """;

        Assert.Equal(["Microsoft.NETCore.App", "Microsoft.AspNetCore.App"], RuntimeFrameworkRule.Frameworks(json).AsEnumerable());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "runtimeOptions": 3 }""")]
    public void AnUnreadableConfigurationNamesNoFramework(string json)
    {
        Assert.Empty(RuntimeFrameworkRule.Frameworks(json));
    }

    [Fact]
    public void AFrameworkIsMissingUnlessDeclaredOrImplied()
    {
        var missing = RuntimeFrameworkRule.Missing(
            ["Microsoft.NETCore.App", "microsoft.aspnetcore.app", "Microsoft.WindowsDesktop.App"],
            [new FrameworkReference("Microsoft.AspNetCore.App")]);

        Assert.Equal(["Microsoft.WindowsDesktop.App"], missing.AsEnumerable());
    }

    [Theory]
    [InlineData("/lib/Other.dll", "", "Microsoft.NETCore.App")]
    [InlineData("/packs/Microsoft.AspNetCore.App.Ref/Http.dll", "", "Microsoft.NETCore.App,Microsoft.AspNetCore.App")]
    [InlineData("/packs/Microsoft.WindowsDesktop.App.Ref/WindowsBase.dll", "Microsoft.WindowsDesktop.App", "Microsoft.NETCore.App,Microsoft.WindowsDesktop.App")]
    [InlineData("/packs/Microsoft.WindowsDesktop.App.Ref/WindowsBase.dll", "", "Microsoft.NETCore.App")]
    [InlineData("/packs/Microsoft.AspNetCore.App.Ref/Http.dll", "Microsoft.WindowsDesktop.App", "Microsoft.NETCore.App,Microsoft.AspNetCore.App,Microsoft.WindowsDesktop.App")]
    public void AProgramRunsOnTheSharedFrameworksItReferences(string path, string declared, string expected)
    {
        var shared = RuntimeFrameworkRule.Shared([path], declared.Length == 0 ? default : [new FrameworkReference(declared)]);

        Assert.Equal(expected, string.Join(",", shared));
    }
}
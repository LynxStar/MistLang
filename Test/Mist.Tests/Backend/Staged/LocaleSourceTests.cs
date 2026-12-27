using Mist.Backends.CSharpTranspiler.Staged.Printing;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Backend.Staged;

[Trait("Tier", "1")]
public sealed class LocaleSourceTests
{
    [Fact]
    public void OnlyWindowsExecutablesInitializeTheLocale()
    {
        var sources = new Sources("App", []);
        var windows = StagedLocale.Add(sources, TargetPlatform.Windows, ProjectOutputType.Executable, () => "runtime");

        var file = Assert.Single(windows.Files);
        Assert.Contains("runtime", file.Content);
        Assert.Contains("ModuleInitializer", file.Content);
        Assert.Contains("PosixLocale.Apply()", file.Content);
        Assert.Same(sources, StagedLocale.Add(sources, TargetPlatform.Windows, ProjectOutputType.Library, () => throw new InvalidOperationException()));
        Assert.Same(sources, StagedLocale.Add(sources, TargetPlatform.Linux, ProjectOutputType.Executable, () => throw new InvalidOperationException()));
    }
}
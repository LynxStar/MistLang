using Mist.Backends.CSharpTranspiler.Emitter.Printing;
using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Backend.Emitter;

[Trait("Tier", "1")]
public sealed class LocaleSourceTests
{
    [Fact]
    public void OnlyWindowsExecutablesInitializeTheLocale()
    {
        var sources = new Sources("App", []);
        var windows = LocaleSource.Add(sources, TargetPlatform.Windows, ProjectOutputType.Executable, () => "runtime");

        var file = Assert.Single(windows.Files);
        Assert.Contains("runtime", file.Content);
        Assert.Contains("ModuleInitializer", file.Content);
        Assert.Contains("PosixLocale.Apply()", file.Content);
        Assert.Same(sources, LocaleSource.Add(sources, TargetPlatform.Windows, ProjectOutputType.Library, () => throw new InvalidOperationException()));
        Assert.Same(sources, LocaleSource.Add(sources, TargetPlatform.Linux, ProjectOutputType.Executable, () => throw new InvalidOperationException()));
    }
}
using Mist.Backends.CSharpTranspiler;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InstalledRuntimeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("mist-installed-runtime-");

    [Fact]
    public void ACompilerWithACoreLibraryFileReadsTheRuntimeBesideIt()
    {
        var beside = Install("8.0.1");
        _ = Install("10.0.2");

        Assert.Equal(beside, InstalledRuntime.Directory(Path.Combine(beside, "System.Private.CoreLib.dll"), root.FullName, new Version(10, 0, 5)));
    }

    [Theory]
    [InlineData(10, "10.0.2")]
    [InlineData(12, "9.0.4")]
    public void ASingleFileCompilerReadsTheInstalledRuntimeOfItsVersionOrTheNewestName(int major, string expected)
    {
        foreach(var version in new[] { "8.0.1", "10.0.2", "9.0.4" })
        {
            _ = Install(version);
        }

        Assert.Equal(expected, Path.GetFileName(InstalledRuntime.Directory("", root.FullName, new Version(major, 0, 5))));
    }

    [Fact]
    public void ASingleFileCompilerWithoutAnInstalledRuntimeHasNone()
    {
        Assert.Null(InstalledRuntime.Directory("", root.FullName, new Version(10, 0)));
        Assert.Null(InstalledRuntime.Directory("", null, new Version(10, 0)));
    }

    public void Dispose()
    {
        root.Delete(recursive: true);
    }

    private string Install(string version)
    {
        return Directory.CreateDirectory(Path.Combine(root.FullName, "shared", "Microsoft.NETCore.App", version)).FullName;
    }
}
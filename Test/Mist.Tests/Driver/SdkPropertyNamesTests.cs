using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "2")]
public sealed class SdkPropertyNamesTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("mist_sdk_properties_").FullName;

    public void Dispose()
    {
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void EveryPropertyABuildFileReads_IsFound_AndNoOther()
    {
        Write("a.props", "<Import Project=\"$(FirstImport)\" Condition=\"Exists('$( Second )')\" />");
        Write("b.targets", "<X>$([System.IO.Path]::Combine('$(Third)', '@(Item)'))</X><Unread />");
        Write("c.txt", "$(NotABuildFile)");

        Assert.Equal(["FirstImport", "Second", "Third"], Find("sdk 1").Order());
    }

    [Theory]
    [InlineData("sdk 1", false, "Old")]
    [InlineData("sdk 2", false, "New")]
    [InlineData("sdk 1", true, "New")]
    public void KeptNames_ServeOnlyTheSameSdk_AndOnlyUndamaged(string sdk, bool damaged, string expected)
    {
        Write("a.props", "$(Old)");
        _ = Find("sdk 1");
        Write("a.props", "$(New)");
        if(damaged)
        {
            File.AppendAllText(Path.Combine(root, "names.cache"), "x");
        }

        Assert.Equal([expected], Find(sdk));
    }

    [Fact]
    public void ABuildFileThatCannotBeRead_IsAnIOException_AndKeepsNoNames()
    {
        Write("a.props", "$(First)");
        Write("b.props", "$(Second)");
        using(File.Open(Path.Combine(root, "sdk", "b.props"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _ = Assert.Throws<IOException>(() => Find("sdk 1"));
        }

        Assert.Equal(["First", "Second"], Find("sdk 1").Order());
    }

    private HashSet<string> Find(string sdk)
    {
        return SdkPropertyNames.Find(Path.Combine(root, "names.cache"), sdk, [Path.Combine(root, "sdk")]);
    }

    private void Write(string name, string contents)
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root, "sdk")).FullName, name), contents);
    }
}
using System.Collections;
using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "2")]
public sealed class BuildSurroundingsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"mist_surroundings_{Guid.NewGuid():N}");
    private readonly string project;

    public BuildSurroundingsTests()
    {
        project = Directory.CreateDirectory(Path.Combine(root, "src", "Lib")).FullName;
    }

    public void Dispose()
    {
        Directory.Delete(root, recursive: true);
    }

    [Theory]
    [InlineData("Directory.Build.props")]
    [InlineData("Directory.Build.targets")]
    [InlineData("Directory.Build.rsp")]
    [InlineData("Directory.Packages.props")]
    [InlineData("global.json")]
    public void AFileAboveTheProjectWithInputsOfItsOwn_CannotBeChecked(string name)
    {
        File.WriteAllText(Path.Combine(root, name), "");

        Assert.False(BuildSurroundings.AddAncestors([], project));
    }

    [Theory]
    [InlineData("nuget.config")]
    [InlineData(".editorconfig")]
    [InlineData(".globalconfig")]
    public void AConfigurationFileAboveTheProject_IsAnInput(string name)
    {
        var before = new List<string>();
        var added = new List<string>();
        var edited = new List<string>();

        _ = BuildSurroundings.AddAncestors(before, project);
        File.WriteAllText(Path.Combine(root, name), "a");
        _ = BuildSurroundings.AddAncestors(added, project);
        File.WriteAllText(Path.Combine(root, name), "ab");
        _ = BuildSurroundings.AddAncestors(edited, project);

        Assert.NotEqual(before, added);
        Assert.NotEqual(added, edited);
    }

    [Fact]
    public void AVariable_IsAnInput_UnlessOnlyTheShellReadsIt()
    {
        var facts = new List<string>();

        Assert.True(BuildSurroundings.AddEnvironment(facts, new Hashtable { ["Nullable"] = "disable", ["PWD"] = "/work" }));

        Assert.Equal(["Nullable=disable"], facts);
    }

    [Fact]
    public void AVariableThatNamesAnImport_CannotBeChecked()
    {
        Assert.False(BuildSurroundings.AddEnvironment(
            [], new Hashtable { ["CustomBeforeMicrosoftCommonProps"] = "/work/extra.props" }));
    }
}
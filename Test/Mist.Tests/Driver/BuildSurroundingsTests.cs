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

        Assert.True(AddVariable(facts, "Nullable", "disable"));
        Assert.True(AddVariable(facts, "PWD", "/work"));

        Assert.Equal(["Nullable=disable"], facts);
    }

    [Theory]
    [InlineData("CustomBeforeMicrosoftCommonProps")]
    [InlineData("AfterMicrosoftNETSdkTargets")]
    [InlineData("AfterMicrosoftNetSdkProps")]
    [InlineData("NuGetPropsFile")]
    [InlineData("CSharpCoreTargetsPath")]
    [InlineData("LanguageTargets")]
    [InlineData("BaseIntermediateOutputPath")]
    [InlineData("BaseOutputPath")]
    [InlineData("UseArtifactsOutput")]
    public void AVariableThatRedirectsTheBuild_CannotBeChecked(string name)
    {
        Assert.False(AddVariable([], name, "value"));
    }

    [Theory]
    [InlineData("key.snk")]
    [InlineData("other;key.snk")]
    [InlineData("missing/key.snk")]
    public void AVariableTheSdkReads_CannotBeCheckedWhenItNamesAPath(string value)
    {
        File.WriteAllText(Path.Combine(project, "key.snk"), "a");

        Assert.False(AddVariable([], "AssemblyOriginatorKeyFile", value));
    }

    [Fact]
    public void AFileNamedByAnyOtherVariable_IsAnInput()
    {
        var file = Path.Combine(root, "hook.dll");
        var before = new List<string>();
        var edited = new List<string>();

        File.WriteAllText(file, "a");
        Assert.True(AddVariable(before, "SOME_HOOK", file));
        File.WriteAllText(file, "ab");
        Assert.True(AddVariable(edited, "SOME_HOOK", file));

        Assert.NotEqual(before, edited);
    }

    private bool AddVariable(List<string> facts, string name, string value)
    {
        var sdkProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ASSEMBLYORIGINATORKEYFILE", "Nullable" };
        return BuildSurroundings.AddEnvironment(facts, new Hashtable { [name] = value }, sdkProperties, project);
    }
}
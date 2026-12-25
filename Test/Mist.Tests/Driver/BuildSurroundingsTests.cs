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

        Assert.True(AddVariable(facts, "SOME_FLAG", "on"));
        Assert.True(AddVariable(facts, "PWD", "/work"));

        Assert.Equal(["SOME_FLAG=on"], facts);
    }

    [Theory]
    [InlineData("AfterMicrosoftNETSdkTargets", "extra.targets")]
    [InlineData("AssemblyOriginatorKeyFile", "missing/key.snk")]
    [InlineData("BaseIntermediateOutputPath", "elsewhere")]
    [InlineData("KeyContainerName", "container")]
    [InlineData("PreBuildEvent", "cd %EXTDIR% && copy Api.cs %LIBDIR%")]
    [InlineData("POSTBUILDEVENT", "generate")]
    public void AVariableTheSdkReads_CannotBeChecked(string name, string value)
    {
        Assert.False(AddVariable([], name, value));
    }

    [Theory]
    [InlineData("OS", "Windows_NT")]
    [InlineData("LOCALAPPDATA", "/home/me/local")]
    [InlineData("DOTNET_HOST_PATH", "/usr/bin/dotnet")]
    public void AVariableEveryMachineSets_IsAnInputEvenWhenTheSdkReadsIt(string name, string value)
    {
        var facts = new List<string>();

        Assert.True(AddVariable(facts, name, value));

        Assert.Equal([$"{name}={value}"], facts);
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
        var sdkProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AfterMicrosoftNETSdkTargets", "AssemblyOriginatorKeyFile", "BaseIntermediateOutputPath", "KeyContainerName",
            "PreBuildEvent", "PostBuildEvent", "OS", "LOCALAPPDATA", "DOTNET_HOST_PATH",
        };
        return BuildSurroundings.AddEnvironment(facts, new Hashtable { [name] = value }, sdkProperties, project);
    }
}
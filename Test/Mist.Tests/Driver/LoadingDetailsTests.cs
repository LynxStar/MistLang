using Mist.Driver;
using Mist.Driver.Contracts;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class LoadingDetailsTests
{
    private static readonly MistCompilation Empty = new([]);

    [Fact]
    public void ACompilationWithNoExternalReference_ReportsItsFilesAlone()
    {
        Assert.Equal(
            ["0 stdlib files", "0 referenced project files", "0 user files"],
            CompilerDriver.LoadingDetails(Empty, builtCSharpProjects: 0, externalAssemblies: 0));
    }

    [Theory]
    [InlineData(1, 2, "1 C# projects built", "2 external assemblies")]
    [InlineData(0, 1, "0 C# projects built", "1 external assemblies")]
    public void ExternalReferencesIncludeBothCounts(int builtCSharpProjects, int externalAssemblies, string projects, string assemblies)
    {
        var details = CompilerDriver.LoadingDetails(Empty, builtCSharpProjects, externalAssemblies);

        Assert.Equal([projects, assemblies], details.Skip(3));
    }

    [Fact]
    public void ARuntimeIdentifier_IsStatedLast()
    {
        var details = CompilerDriver.LoadingDetails(Empty, builtCSharpProjects: 1, externalAssemblies: 1, runtimeIdentifier: "osx-arm64");

        Assert.Equal(["1 C# projects built", "1 external assemblies", "runtime identifier osx-arm64"], details.Skip(3));
    }

    [Fact]
    public void ARuntimeIdentifierWithoutExternalReferences_FollowsTheFiles()
    {
        var details = CompilerDriver.LoadingDetails(Empty, builtCSharpProjects: 0, externalAssemblies: 0, runtimeIdentifier: "linux-x64");

        Assert.Equal(["runtime identifier linux-x64"], details.Skip(3));
    }
}
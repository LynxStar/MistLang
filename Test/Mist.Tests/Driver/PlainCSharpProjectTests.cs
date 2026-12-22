using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "1")]
public sealed class PlainCSharpProjectTests
{
    [Fact]
    public void LiteralPropertiesOfAnSdkProject_ArePlain()
    {
        Assert.True(PlainCSharpProject.Accepts(Project(
            "<PropertyGroup><!-- why --><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup>")));
    }

    [Theory]
    [InlineData("<Import Project=\"../shared.props\" />")]
    [InlineData("<Target Name=\"T\" BeforeTargets=\"Build\" />")]
    [InlineData("<ItemGroup><Compile Include=\"../Shared/A.cs\" /></ItemGroup>")]
    [InlineData("<ItemGroup><ProjectReference Include=\"../B/B.csproj\" /></ItemGroup>")]
    [InlineData("<PropertyGroup><ApplicationIcon>../a.ico</ApplicationIcon></PropertyGroup>")]
    [InlineData("<PropertyGroup><AssemblyName>$(Other)</AssemblyName></PropertyGroup>")]
    [InlineData("<PropertyGroup Condition=\"Exists('../x')\"><Nullable>enable</Nullable></PropertyGroup>")]
    [InlineData("<PropertyGroup><Nullable Condition=\"Exists('../x')\">enable</Nullable></PropertyGroup>")]
    public void AnythingThatCanNameAnotherInput_IsNotPlain(string content)
    {
        Assert.False(PlainCSharpProject.Accepts(Project(content)));
    }

    [Theory]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk.Web\" />")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\" DefaultTargets=\"Other\" />")]
    [InlineData("<Project />")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">")]
    public void AnotherShapeOfProject_IsNotPlain(string text)
    {
        Assert.False(PlainCSharpProject.Accepts(text));
    }

    private static string Project(string content)
    {
        return $"<Project Sdk=\"Microsoft.NET.Sdk\">{content}</Project>";
    }
}
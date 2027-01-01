using System.Xml.Linq;

namespace Mist.CLI.Tests;

[Trait("Tier", "3")]
public class CsprojConfigurationTests
{
    private static readonly XDocument CsprojXml = LoadCsproj();

    private static XDocument LoadCsproj()
    {
        var dir = AppContext.BaseDirectory;
        while(dir is not null && !File.Exists(Path.Combine(dir, "Mist.slnx")))
        {
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(dir);

        var csprojPath = Path.Combine(dir, "Source", "Mist.CLI", "Mist.CLI.csproj");
        Assert.True(File.Exists(csprojPath), $"Mist.CLI.csproj not found at {csprojPath}");

        return XDocument.Load(csprojPath);
    }

    private static string? GetPropertyValue(string propertyName)
    {
        return CsprojXml
            .Descendants(propertyName)
            .FirstOrDefault()
            ?.Value;
    }

    [Theory]
    [InlineData("AssemblyName", "mist")]
    [InlineData("PublishSingleFile", "true")]
    [InlineData("SelfContained", "true")]
    [InlineData("PublishTrimmed", "true")]
    public void PublishProperties_HaveExpectedValues(string propertyName, string expected)
    {
        var value = GetPropertyValue(propertyName);
        Assert.Equal(expected, value);
    }
}
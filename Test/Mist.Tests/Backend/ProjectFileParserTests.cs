using Mist.Common.Diagnostics;
using Mist.Driver;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class ProjectFileParserTests
{
    private static string CreateTempProjectDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mist_unit_{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteToml(string projectDir, string tomlContent)
    {
        File.WriteAllText(Path.Combine(projectDir, ProjectFileParser.FileName), tomlContent);
    }

    [Fact]
    public void MissingToml_ReportsFileNotFound()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.Null(result);
            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal("MIST0049", diags[0].Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, diags[0].Severity);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("version = \"1.0.0\"", "MIST0052")]
    [InlineData("name = [[[invalid toml content", "MIST0051")]
    public void InvalidProjectHeader_ReportsError(string toml, string expectedDiagnostic)
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, toml);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.Null(result);
            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal(expectedDiagnostic, diags[0].Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, diags[0].Severity);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void NameExactly128Chars_IsAccepted()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            var name = new string('a', 128);
            WriteToml(projectDir, $"name = \"{name}\"");

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.Equal(name, result.Name);
            Assert.False(diagnostics.HasErrors);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void Name129Chars_ReportsNameTooLong()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            var name = new string('a', 129);
            WriteToml(projectDir, $"name = \"{name}\"");

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.Null(result);
            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal("MIST0055", diags[0].Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, diags[0].Severity);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("""
        name = "MyApp"

        [references]
        BadRef = { description = "no path here" }
        """, "MIST0060")]
    [InlineData("""
        name = "MyApp"

        [references]
        BadRef = { path = "" }
        """, "MIST0061")]
    public void MissingOrEmptyReferencePath_ReportsError(string toml, string expectedDiagnostic)
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, toml);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.Null(result);
            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal(expectedDiagnostic, diags[0].Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, diags[0].Severity);
            Assert.Contains("mist.toml", diags[0].Message);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void NoReferencesSection_ReturnsEmptyReferences()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, """
                name = "MyApp"
                namespace_root = "MyApp"
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            Assert.Equal("MyApp", result.Name);
            Assert.Empty(result.References);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("libs/SharedLib/mist.toml")]
    [InlineData("libs/SharedLib")]
    public void ReferencePath_ResolvesToMistToml(string path)
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, $$"""
                name = "MyApp"

                [references]
                SharedLib = { path = "{{path}}" }
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            _ = Assert.Single(result.References);

            var expected = Path.GetFullPath(Path.Combine(projectDir, "libs", "SharedLib", "mist.toml"));
            Assert.Equal(expected, result.References[0].Path);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void ReferenceWithAbsolutePath_UsedDirectlyAfterCanonicalization()
    {
        var projectDir = CreateTempProjectDir();
        var targetDir = CreateTempProjectDir();
        try
        {
            var absolutePath = Path.Combine(targetDir, "mist.toml");
            // A TOML basic string reads a backslash as an escape.
            var tomlPath = absolutePath.Replace("\\", "/");

            WriteToml(projectDir, $$"""
                name = "MyApp"

                [references]
                TargetLib = { path = "{{tomlPath}}" }
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            _ = Assert.Single(result.References);

            var expected = Path.GetFullPath(absolutePath);
            Assert.Equal(expected, result.References[0].Path);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
            Directory.Delete(targetDir, recursive: true);
        }
    }

    [Fact]
    public void ReferenceWithDotDotSegments_CanonicalizesCorrectly()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, """
                name = "MyApp"

                [references]
                SharedLib = { path = "../sibling/sub/../SharedLib" }
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            _ = Assert.Single(result.References);

            var expected = Path.GetFullPath(
                Path.Combine(projectDir, "..", "sibling", "SharedLib", "mist.toml"));
            Assert.Equal(expected, result.References[0].Path);
            Assert.DoesNotContain("..", result.References[0].Path);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }
}
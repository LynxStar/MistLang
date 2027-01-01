using Mist.Common.Diagnostics;
using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "3")]
public sealed class ProjectFileParserFrameworkReferencesTests
{
    private static string CreateTempProjectDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mist_fwref_test_{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteToml(string projectDir, string tomlContent)
    {
        File.WriteAllText(Path.Combine(projectDir, ProjectFileParser.FileName), tomlContent);
    }

    [Theory]
    [InlineData("""
        name = "MyApp"

        [framework_references]
        "Microsoft.AspNetCore.App" = true
        """)]
    [InlineData("""
        name = "MyApp"

        [framework_references]
        "Microsoft.AspNetCore.App" = true
        "  Microsoft.AspNetCore.App  " = true
        """)]
    public void EnabledFrameworkReference_IsIncludedOnce(string toml)
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, toml);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            _ = Assert.Single(result.FrameworkReferences);
            Assert.Equal("Microsoft.AspNetCore.App", result.FrameworkReferences[0].Name);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("""
        name = "MyApp"

        [framework_references]
        "Microsoft.AspNetCore.App" = false
        """)]
    [InlineData("""
        name = "MyApp"
        """)]
    public void NoEnabledFrameworkReferences_ProducesEmptyList(string toml)
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, toml);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            Assert.Empty(result.FrameworkReferences);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void MixedTrueAndFalseEntries_OnlyTrueIncluded()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, """
                name = "MyApp"

                [framework_references]
                "Microsoft.AspNetCore.App" = true
                "Microsoft.WindowsDesktop.App" = false
                "Microsoft.NETCore.App" = true
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            Assert.Equal(2, result.FrameworkReferences.Length);

            var names = result.FrameworkReferences.Select(f => f.Name).ToHashSet();
            Assert.Contains("Microsoft.AspNetCore.App", names);
            Assert.Contains("Microsoft.NETCore.App", names);
            Assert.DoesNotContain("Microsoft.WindowsDesktop.App", names);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("""
        name = "MyApp"
        framework_references = "not a table"
        """, "MIST0088")]
    [InlineData("""
        name = "MyApp"

        [framework_references]
        "Microsoft.AspNetCore.App" = 1
        """, "MIST0091")]
    [InlineData("""
        name = "MyApp"

        [framework_references]
        "   " = true
        """, "MIST0089")]
    public void InvalidFrameworkReferences_ReportErrorAndAreExcluded(string toml, string expectedDiagnostic)
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, toml);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.Empty(result.FrameworkReferences);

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
    public void FrameworkReferenceWithStringValue_ReportsInvalidValueAndExcludes()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, """
                name = "MyApp"

                [framework_references]
                "Microsoft.AspNetCore.App" = "yes"
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.Empty(result.FrameworkReferences);

            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal("MIST0091", diags[0].Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, diags[0].Severity);
            Assert.Contains("Microsoft.AspNetCore.App", diags[0].Message);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void InvalidValueEntry_DoesNotPreventSiblingTrueEntry()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            WriteToml(projectDir, """
                name = "MyApp"

                [framework_references]
                "Microsoft.AspNetCore.App" = "yes"
                "Microsoft.NETCore.App" = true
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);

            _ = Assert.Single(result.FrameworkReferences);
            Assert.Equal("Microsoft.NETCore.App", result.FrameworkReferences[0].Name);

            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal("MIST0091", diags[0].Number.Value);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void FrameworkReferenceNameExceeding256Chars_ReportsInvalidNameAndExcludes()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            var longName = new string('a', 257);
            WriteToml(projectDir, $"""
                name = "MyApp"

                [framework_references]
                "{longName}" = true
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.Empty(result.FrameworkReferences);

            var diags = diagnostics.ToImmutableArray();
            _ = Assert.Single(diags);
            Assert.Equal("MIST0090", diags[0].Number.Value);
            Assert.Equal(DiagnosticSeverity.Error, diags[0].Severity);
            Assert.Contains("256", diags[0].Message);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }

    [Fact]
    public void FrameworkReferenceNameExactly256Chars_IsAccepted()
    {
        var projectDir = CreateTempProjectDir();
        try
        {
            var name256 = new string('a', 256);
            WriteToml(projectDir, $"""
                name = "MyApp"

                [framework_references]
                "{name256}" = true
                """);

            var diagnostics = new DiagnosticBag();
            var result = ProjectFileParser.Parse(projectDir, diagnostics);

            Assert.NotNull(result);
            Assert.False(diagnostics.HasErrors);
            _ = Assert.Single(result.FrameworkReferences);
            Assert.Equal(name256, result.FrameworkReferences[0].Name);
        }
        finally
        {
            Directory.Delete(projectDir, recursive: true);
        }
    }
}
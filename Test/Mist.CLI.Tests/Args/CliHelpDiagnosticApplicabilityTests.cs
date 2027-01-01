using System.Text.RegularExpressions;
using Mist.CLI.Args;

namespace Mist.CLI.Tests.Args;

[Trait("Tier", "1")]
public sealed class CliHelpDiagnosticApplicabilityTests
{
    [Fact]
    public void ListsCommandsThatAcceptDiagnosticControls()
    {
        var commands = ReadList(@"(?:^|[.;\n])\s*diagnostic\s+controls\s+apply\s+to\s+([^.;]+?)[.;]");

        Assert.Equal(["build", "clean", "inspect", "restore", "run", "test"], commands);
    }

    [Fact]
    public void ListsOnlyTheThreeDiagnosticControlsAcceptedInLexMode()
    {
        var controls = ReadList(@"(?:^|[.;\n])\s*lex\s+mode\s+accepts\s+(?:only\s+)?([^.;]+?)(?:\s+only)?\s*[.;]");

        Assert.Equal(["file", "format", "minimum severity"], controls);
    }

    [Fact]
    public void IdentifiesSteeringAndVersionAsAcceptingNoDiagnosticControls()
    {
        var commands = ReadList(@"(?:^|[.;\n])\s*lex\s+mode\s+accepts\s+[^.;]+[.;]\s*([^.;]+?)\s+accept\s+none\s*[.;]");

        Assert.Equal(["steering", "version"], commands);
    }

    private static string[] ReadList(string pattern)
    {
        using var writer = new StringWriter();
        CliHelp.Write(writer);

        var match = Regex.Match(writer.ToString().ToLowerInvariant(), pattern);
        Assert.True(match.Success, $"Missing diagnostic control guidance matching '{pattern}'.");

        return Regex.Split(match.Groups[1].Value, @"[,/]|\band\b")
            .Select(item => Regex.Replace(item.Trim(), @"\s+", " "))
            .Where(item => item.Length > 0)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }
}
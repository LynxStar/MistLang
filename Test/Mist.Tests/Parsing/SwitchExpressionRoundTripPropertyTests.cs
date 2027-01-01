// Feature: switch-expressions, Property 1: Parse–Print–Parse Round Trip
// **Validates: Requirements 11.6**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class SwitchExpressionRoundTripPropertyTests
{
    // ─── Arbitrary registration ──────────────────────────────────────────

    public static Arbitrary<SwitchExpressionSourceScenario> ArbitrarySwitchExpressionSourceScenario()
    {
        return MistSwitchExpressionGenerator.GenSwitchExpressionSource().ToArbitrary();
    }

    // ─── Helpers ────────────────────────────────────────────────────────────

    // ═══════════════════════════════════════════════════════════════════════
    // Property 1: Parse–Print–Parse Round Trip
    //
    // Structural equivalence of the two parses is checked through their printed forms:
    // equivalent ASTs print identically.
    // ═══════════════════════════════════════════════════════════════════════

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SwitchExpressionRoundTripPropertyTests) })]
    public Property RoundTrip_SwitchExpression_ParsePrintParseIsIdempotent(SwitchExpressionSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        if(string.IsNullOrWhiteSpace(printed1))
        {
            return false.ToProperty().Label("printed1 was empty");
        }

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");

        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        return (printed1 == printed2).ToProperty()
            .Label($"Round-trip mismatch.\nScenario: {scenario.Description}\nSource:\n{scenario.Source}\nPrinted1:\n{printed1}\nPrinted2:\n{printed2}");
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SwitchExpressionRoundTripPropertyTests) })]
    public Property RoundTrip_PrintedOutputContainsSwitchKeyword(SwitchExpressionSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        var containsSwitchSyntax = printed1.Contains(" switch {");

        return containsSwitchSyntax.ToProperty()
            .Label($"No switch keyword found in output:\n{printed1}\nScenario: {scenario.Description}");
    }
}
// Feature: tuple-pattern-matching, Property 1: Pretty-print round-trip
// **Validates: Requirements 1.1, 1.3, 1.4, 5.1, 6.1, 6.2, 6.3**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class TuplePositionalPatternRoundTripPropertyTests
{
    public static Arbitrary<TuplePositionalPatternSourceScenario> ArbitraryTuplePositionalPatternSourceScenario()
    {
        return MistTuplePositionalPatternGenerator.GenTuplePositionalPatternSource().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(TuplePositionalPatternRoundTripPropertyTests) })]
    public Property RoundTrip_TuplePositionalPattern_PrintParseReprintIsIdentical(
        TuplePositionalPatternSourceScenario scenario)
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

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(TuplePositionalPatternRoundTripPropertyTests) })]
    public Property RoundTrip_PrintedOutputContainsTuplePositionalPatternSyntax(
        TuplePositionalPatternSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        var containsIsExpression = printed1.Contains(" is (");

        return containsIsExpression.ToProperty()
            .Label($"No tuple positional pattern syntax found in output:\n{printed1}\nScenario: {scenario.Description}");
    }
}
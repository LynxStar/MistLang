// Feature: enums, Property 1: Enum declaration round-trip
// **Validates: Requirements 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 12.1**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class EnumRoundTripPropertyTests
{
    public static Arbitrary<EnumSourceScenario> ArbitraryEnumSourceScenario()
    {
        return MistEnumGenerator.GenEnumSource().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(EnumRoundTripPropertyTests) })]
    public Property RoundTrip_EnumDeclaration_PrintParseIsIdempotent(EnumSourceScenario scenario)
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
            .Label($"Round-trip mismatch.\nSource: {scenario.Source}\nPrinted1:\n{printed1}\nPrinted2:\n{printed2}");
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(EnumRoundTripPropertyTests) })]
    public Property RoundTrip_PrintedOutputContainsEnumKeyword(EnumSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        var containsEnumSyntax = printed1.Contains("enum ");

        return containsEnumSyntax.ToProperty()
            .Label($"No enum keyword found in output:\n{printed1}");
    }
}
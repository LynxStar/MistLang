// Feature: ownership-system, Property 1: Ownership-annotated round-trip parsing
// **Validates: Requirements 20.1, 20.2, 20.3, 2.1, 2.2, 2.3, 2.4, 2.5**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class OwnershipRoundTripPropertyTests
{
    public static Arbitrary<OwnershipSourceScenario> ArbitraryOwnershipSourceScenario()
    {
        return MistOwnershipGenerator.GenOwnershipSource().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(OwnershipRoundTripPropertyTests) })]
    public Property RoundTrip_OwnershipAnnotatedDeclaration_PrintParseIsIdempotent(OwnershipSourceScenario scenario)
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

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(OwnershipRoundTripPropertyTests) })]
    public Property RoundTrip_OwnershipSpecifiersPreserved(OwnershipSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        if(string.IsNullOrWhiteSpace(printed1))
        {
            return false.ToProperty().Label("printed1 was empty");
        }

        var containsOwnership = printed1.Contains("owned ") ||
                                printed1.Contains("borrowed ") ||
                                printed1.Contains("readonly ref ") ||
                                printed1.Contains("frozen ");

        return containsOwnership.ToProperty()
            .Label($"No ownership specifier found in output.\nSource: {scenario.Source}\nPrinted:\n{printed1}");
    }
}
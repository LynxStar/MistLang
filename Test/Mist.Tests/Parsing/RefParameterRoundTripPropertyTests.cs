// Feature: ref-parameters, Property 1: Pretty Printer Round-Trip
// **Validates: Requirements 11.1, 11.2, 11.3, 11.4, 11.5, 11.6**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class RefParameterRoundTripPropertyTests
{
    public static Arbitrary<RefParameterRoundTripScenario> ArbitraryRefParameterRoundTripScenario()
    {
        return MistRefParameterRoundTripGenerator.GenScenario().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(RefParameterRoundTripPropertyTests) })]
    public Property RoundTrip_RefAnnotatedSource_PrintParseIsIdempotent(RefParameterRoundTripScenario scenario)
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
}
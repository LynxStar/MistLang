// Feature: newtypes, Property 8: Pretty-printer round-trip
// **Validates: Requirements 4.1, 4.2**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class NewtypeRoundTripPropertyTests
{
    public static Arbitrary<NewtypeSourceScenario> ArbitraryNewtypeSourceScenario()
    {
        return MistNewtypeGenerator.GenNewtypeSource().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(NewtypeRoundTripPropertyTests) })]
    public Property RoundTrip_Newtype_PrintParseIsIdempotent(NewtypeSourceScenario scenario)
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
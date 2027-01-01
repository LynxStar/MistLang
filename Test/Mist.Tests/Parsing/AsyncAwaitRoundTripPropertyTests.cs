// Feature: structured-concurrency, Property 1: Async/Await Syntax Round-Trip
// **Validates: Requirements 12.3, 12.4, 12.5, 12.6, 12.7**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

/// Printed-text equality stands in for structural AST equality because the printer is deterministic and one-to-one on structure.
[Trait("Tier", "2")]
public class AsyncAwaitRoundTripPropertyTests
{
    public static Arbitrary<AsyncAwaitSourceScenario> ArbitraryAsyncAwaitSourceScenario()
    {
        return MistAsyncAwaitGenerator.GenAsyncAwaitSource().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(AsyncAwaitRoundTripPropertyTests) })]
    public Property RoundTrip_AsyncAwait_ParsePrintParseIsIdempotent(AsyncAwaitSourceScenario scenario)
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

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(AsyncAwaitRoundTripPropertyTests) })]
    public Property RoundTrip_PrintedOutputContainsAsyncKeyword(AsyncAwaitSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        // The output should contain the async keyword (all scenarios include async)
        var containsAsync = printed1.Contains("async");

        return containsAsync.ToProperty()
            .Label($"No 'async' keyword found in output:\n{printed1}\nScenario: {scenario.Description}");
    }
}
// Feature: drop-semantics, Property 21: Parsing round-trip
// **Validates: Requirements 1.1, 1.2**

using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class SubstructuralModifierRoundTripPropertyTests
{
    public static Arbitrary<SubstructuralModifierSourceScenario> ArbitrarySubstructuralModifierSourceScenario()
    {
        return MistSubstructuralModifierGenerator.GenSubstructuralTypeDeclaration().ToArbitrary();
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SubstructuralModifierRoundTripPropertyTests) })]
    public Property RoundTrip_SubstructuralModifierPreserved(SubstructuralModifierSourceScenario scenario)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(scenario.Source, "test.mist");

        var printed1 = MistPrettyPrinter.Print(ast1, scenario.Source);

        if(string.IsNullOrWhiteSpace(printed1))
        {
            return false.ToProperty().Label("printed1 was empty");
        }

        var modifierPreserved = ContainsKeyword(printed1, scenario.Modifier);

        return modifierPreserved.ToProperty()
            .Label($"Modifier '{scenario.Modifier}' not preserved.\nSource:\n{scenario.Source}\nPrinted:\n{printed1}");
    }

    [Property(MaxTest = 100, Arbitrary = new[] { typeof(SubstructuralModifierRoundTripPropertyTests) })]
    public Property RoundTrip_PrintParsePrintIsIdempotent(SubstructuralModifierSourceScenario scenario)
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
            .Label($"Round-trip mismatch.\nSource:\n{scenario.Source}\nPrinted1:\n{printed1}\nPrinted2:\n{printed2}");
    }

    [Theory]
    [InlineData("affine", "class")]
    [InlineData("linear", "class")]
    [InlineData("relevant", "class")]
    [InlineData("affine", "struct")]
    [InlineData("linear", "struct")]
    [InlineData("relevant", "struct")]
    public void RoundTrip_BareModifier_Preserved(string discipline, string kind)
    {
        var source = $"{discipline} {kind} Foo\n{{\n}}";
        var ast = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed = MistPrettyPrinter.Print(ast, source);

        Assert.True(ContainsKeyword(printed, discipline),
            $"Modifier '{discipline}' not preserved. Printed:\n{printed}");
    }

    [Theory]
    [InlineData("public linear class ValueTask")]
    [InlineData("public relevant class Task")]
    [InlineData("public affine class AuthToken")]
    [InlineData("public static linear class Foo")]
    public void RoundTrip_CombinedModifiers_Preserved(string header)
    {
        var source = $"{header}\n{{\n}}";
        var ast = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed = MistPrettyPrinter.Print(ast, source);

        foreach(var keyword in header.Split(' ').Where(w => w is "public" or "static" or "affine" or "linear" or "relevant"))
        {
            Assert.True(ContainsKeyword(printed, keyword),
                $"Keyword '{keyword}' not preserved. Printed:\n{printed}");
        }
    }

    /// <summary>Matches whole words only, so a keyword inside a type name is not a false positive.</summary>
    private static bool ContainsKeyword(string text, string keyword)
    {
        var index = 0;
        while((index = text.IndexOf(keyword, index, StringComparison.Ordinal)) >= 0)
        {
            var before = index == 0 || !IsIdentChar(text[index - 1]);
            var afterPos = index + keyword.Length;
            var after = afterPos >= text.Length || !IsIdentChar(text[afterPos]);
            if(before && after)
            {
                return true;
            }

            index = afterPos;
        }

        return false;
    }

    private static bool IsIdentChar(char c)
    {
        return char.IsLetterOrDigit(c) || c == '_';
    }
}
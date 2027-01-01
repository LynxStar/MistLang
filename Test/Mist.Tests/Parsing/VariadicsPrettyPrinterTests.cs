// Feature: variadics - Unit tests for pretty-printer handling of variadic surface forms (Task 2.3)
// **Validates: Requirements 2.1, 2.2, 2.3, 2.4, 2.5**

using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Lexing.Contracts;
using Mist.Parsing;
using Mist.Parsing.Contracts;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class VariadicsPrettyPrinterTests
{
    private static readonly ILexer Lexer = new Mist.Lexing.MistLexer();
    private static readonly IParser Parser = new Mist.Parsing.MistParser();

    private static CompilationUnitNode ParseOrFail(string source)
    {
        var sourceText = new Mist.Common.Source.SourceText("test.mist", source);
        var bag = new DiagnosticBag();
        var tokens = Lexer.Lex(sourceText, bag);
        var result = Parser.Parse(tokens, bag);

        var errors = bag.ToImmutableArray()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(errors.Count == 0,
            $"Unexpected parse errors:\n  {string.Join("\n  ", errors.Select(e => e.Message))}\nSource:\n{source}");

        return Assert.IsType<CompilationUnitNode>(result.Root);
    }

    private static string PrintNormalized(string source)
    {
        var cu = ParseOrFail(source);
        return MistPrettyPrinter.Print(cu, source).Replace("\r\n", "\n");
    }

    [Theory]
    [InlineData("class Foo<params CtorArgs> { }", "class Foo<params CtorArgs> {\n}\n")]
    [InlineData("class Foo<Type[]:TArgs> { }", "class Foo<Type[]:TArgs> {\n}\n")]
    [InlineData("class Foo<Type[2]:TShapes> { }", "class Foo<Type[2]:TShapes> {\n}\n")]
    [InlineData("class Bundle<params TArgs> { public TArgs... Item; }", "class Bundle<params TArgs> {\n    public TArgs... Item;\n}\n")]
    [InlineData("type Action<params TArgs> = Func<TArgs..., void>;", "type Action<params TArgs> = Func<TArgs..., void>;\n")]
    [InlineData("class C<params TArgs> { void M(params TArgs args) { Consume(args...); } }", "class C<params TArgs> {\n    void M(params TArgs args) {\n        Consume(args...);\n    }\n}\n")]
    [InlineData("class C { void M(params string[] parts) { } }", "class C {\n    void M(params string[] parts) {\n    }\n}\n")]
    public void VariadicSyntax_PrintsExactly(string source, string expected)
    {
        var printed = PrintNormalized(source);

        Assert.Equal(expected, printed);
    }

    [Fact]
    public void FlatTypeArgumentList_PrintsExactly_AndIsNotBracketed()
    {
        var printed = PrintNormalized("class C { Foo<int, string> f; }");

        Assert.Equal("class C {\n    Foo<int, string> f;\n}\n", printed);

        Assert.DoesNotContain("[", printed);
    }

    [Fact]
    public void BracketedPackTypeArgumentList_PrintsExactly_AndIsNotFlattened()
    {
        var printed = PrintNormalized("class C { Foo<[int, string]> f; }");

        Assert.Equal("class C {\n    Foo<[int, string]> f;\n}\n", printed);

        Assert.Contains("Foo<[int, string]>", printed);
    }
}
// Feature: structured-context
// **Validates: Requirements 11.1, 11.2, 11.3, 11.4, 11.5, 11.6**

using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Lexing.Contracts;
using Mist.Parsing;
using Mist.Parsing.Contracts;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class WithStatementPrettyPrinterTests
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

    private static string PrettyPrint(string source)
    {
        var cu = ParseOrFail(source);
        return MistPrettyPrinter.Print(cu, source);
    }

    [Theory]
    [InlineData("class T { public void M() { with var x = 42; } }", "with var x = 42;")]
    [InlineData("class T { public void M() { with MyType x = 42; } }", "with MyType x = 42;")]
    [InlineData("class T { public void M() { with MyType _ = 42; } }", "with MyType _ = 42;")]
    [InlineData("class T { public void M() { with someExpr; } }", "with someExpr;")]
    [InlineData("class T { public void M() { with(someExpr) { } } }", "with (someExpr) {")]
    [InlineData("class T { public void M() with MyType ctx { } }", "void M() with MyType ctx {")]
    [InlineData("class T { public void M() with MyType ctx with OtherType other { } }", "void M() with MyType ctx with OtherType other {")]
    [InlineData("class T { T() with MyType ctx { } }", "T() with MyType ctx {")]
    [InlineData("abstract I { void M() with MyType ctx; }", "void M() with MyType ctx;")]
    public void WithSyntax_PrettyPrintsAsExpected(string source, string expected)
    {
        var printed = PrettyPrint(source);

        Assert.Contains(expected, printed);
    }

    [Theory]
    [InlineData("class T { public void M() { with var x = 42; } }")]
    [InlineData("class T { public void M() { with MyType x = 42; } }")]
    [InlineData("class T { public void M() { with MyType _ = 42; } }")]
    [InlineData("class T { public void M() { with someExpr; } }")]
    [InlineData("class T { public void M() { with(someExpr) { var x = 1; } } }")]
    [InlineData("class T { public void M() with MyType ctx { } }")]
    [InlineData("class T { T() with MyType ctx { } }")]
    [InlineData("abstract I { void M() with MyType ctx; }")]
    public void WithSyntax_RoundTripIsStable(string source)
    {
        var ast1 = ParseOrFail(source);
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParseOrFail(printed1);
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }

    [Fact]
    public void WithBlockStatement_WithBody_PrettyPrintsCorrectly()
    {
        const string source = "class T { public void M() { with(ctx) { var x = 1; } } }";

        var printed = PrettyPrint(source);

        Assert.Contains("with (ctx) {", printed);
        Assert.Contains("var x = 1;", printed);
    }

}
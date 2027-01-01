// Feature: structured-context
// **Validates: Requirements 11.1, 11.2, 11.3, 11.4, 11.5, 11.6**

using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class WithStatementPrettyPrinterTests
{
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
        var printed = ParsedSyntax.PrintFile(source, "test.mist");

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
        var ast1 = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }

    [Fact]
    public void WithBlockStatement_WithBody_PrettyPrintsCorrectly()
    {
        const string source = "class T { public void M() { with(ctx) { var x = 1; } } }";

        var printed = ParsedSyntax.PrintFile(source, "test.mist");

        Assert.Contains("with (ctx) {", printed);
        Assert.Contains("var x = 1;", printed);
    }

}
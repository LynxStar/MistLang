using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.Parsing;
using MistLexer = Mist.Lexing.MistLexer;
using MistParser = Mist.Parsing.MistParser;

namespace Mist.Tests.Parsing;

[Trait("Tier", "3")]
public sealed class SlotBorrowAndMovingPatternSyntaxTests
{
    [Theory]
    [InlineData("class C { void M(borrowed ref Node n) { } }")]
    [InlineData("class C { C(borrowed ref Node n) { } }")]
    [InlineData("class C { void M() { void F(borrowed ref Node n) { } } }")]
    [InlineData("class C { int this[borrowed ref Node n] { get { return 1; } } }")]
    [InlineData("extension(Node self) { void M(borrowed ref Node n) { } }")]
    [InlineData("class C { void M(int a, borrowed ref Node n, borrowed Node b) { } }")]
    public void SourceToAstToPrettyPrinter_BorrowedRefIsASlotBorrowOnEveryParameterList(string source)
    {
        var first = Parse(source);
        var printed = MistPrettyPrinter.Print(first, source);
        var second = Parse(printed);

        var parameter = Assert.Single(Descendants(first).OfType<ParameterNode>(), p => p.Name.Lexeme == "n");
        _ = Assert.IsType<SlotBorrowSpecifierParameterOwnershipSpecifierNode>(parameter.OwnershipSpecifier);
        Assert.Null(parameter.RefModifier);
        Assert.Contains("borrowed ref Node n", printed, StringComparison.Ordinal);
        Assert.Equal(Shape(first), Shape(second));
    }

    [Theory]
    [InlineData("borrowed", typeof(BorrowedSpecifierOwnershipSpecifierNode))]
    [InlineData("frozen", typeof(FrozenSpecifierOwnershipSpecifierNode))]
    public void SourceToAst_RefAheadOfTheSpecifierKeepsBothTokensForTheRuleThatJudgesTheOrder(string specifier, Type expected)
    {
        var root = Parse($"class C {{ void M(ref {specifier} Node n) {{ }} }}");

        var parameter = Assert.Single(Descendants(root).OfType<ParameterNode>());
        _ = Assert.NotNull(parameter.RefModifier);
        var written = Assert.IsType<WrittenOwnershipSpecifierParameterOwnershipSpecifierNode>(parameter.OwnershipSpecifier);
        Assert.IsType(expected, written.Specifier);
    }

    [Theory]
    [InlineData("class C { void M() { borrowed ref Node n = x; } }")]
    [InlineData("class C { borrowed ref Node n; }")]
    [InlineData("class C { borrowed ref Node M() { return x; } }")]
    [InlineData("class C { void M(frozen ref Node n) { } }")]
    public void SourceToAst_BorrowedRefIsNotWrittenOutsideAParameter(string source)
    {
        Assert.NotEmpty(ParseErrors(source));
    }

    [Theory]
    [InlineData("class C { bool M(object x) { return x is owned Node n; } }")]
    [InlineData("class C { int M(object x) { return x switch { owned Node n => 1, _ => 0 }; } }")]
    [InlineData("class C { void M(object x) { if (x is owned Node n && n.Ok) { } } }")]
    public void SourceToAstToPrettyPrinter_OwnedBeforeTheTypeIsAMovingTypePattern(string source)
    {
        var first = Parse(source);
        var printed = MistPrettyPrinter.Print(first, source);
        var second = Parse(printed);

        var moving = Assert.Single(Descendants(first).OfType<MovingTypePatternPrimaryPatternNode>());
        Assert.Equal("n", moving.Name?.Lexeme);
        Assert.DoesNotContain(Descendants(first), node => node is TypePatternPrimaryPatternNode);
        Assert.Contains("owned Node n", printed, StringComparison.Ordinal);
        Assert.Equal(Shape(first), Shape(second));
    }

    [Theory]
    [InlineData("x is owned Node", null)]
    [InlineData("x is owned Node _", "_")]
    public void SourceToAst_AMovingPatternWithNoVariableParsesForTheBinderToRefuse(string test, string? name)
    {
        var root = Parse($"class C {{ bool M(object x) {{ return {test}; }} }}");

        var moving = Assert.Single(Descendants(root).OfType<MovingTypePatternPrimaryPatternNode>());
        Assert.Equal(name, moving.Name?.Lexeme);
    }

    private static CompilationUnitNode Parse(string source)
    {
        var (root, errors) = ParseWithErrors(source);

        Assert.Empty(errors);
        return Assert.IsType<CompilationUnitNode>(root);
    }

    private static IReadOnlyList<Diagnostic> ParseErrors(string source)
    {
        return ParseWithErrors(source).Errors;
    }

    private static (Storm.Runtime.SyntaxNode? Root, IReadOnlyList<Diagnostic> Errors) ParseWithErrors(string source)
    {
        var diagnostics = new DiagnosticBag();
        var text = new SourceText("probe.mist", source);
        var result = new MistParser().Parse(new MistLexer().Lex(text, diagnostics), diagnostics);

        return (result.Root, diagnostics.ToImmutableArray().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList());
    }

    private static IEnumerable<Storm.Runtime.SyntaxNode> Descendants(Storm.Runtime.SyntaxNode node)
    {
        yield return node;

        foreach(var child in node.Children().Where(child => child is not null))
        {
            foreach(var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static string Shape(Storm.Runtime.SyntaxNode node)
    {
        return $"{node.GetType().Name}({string.Join(",", node.Children().Where(child => child is not null).Select(Shape))})";
    }
}
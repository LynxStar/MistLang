// Tier 1 (Unit): the parser alone. A member name may be qualified by one closing of an abstract
// (explicit-closing-implementations Requirement 1), and the qualifier is a name with arguments, not a type.

using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Lexing;
using Mist.Parsing;

namespace Mist.Tests;

[Trait("Tier", "1")]
public sealed class ClosingQualifierParseTests
{
    [Theory]
    [InlineData("int IA<1>.Size() { return 17; }", "IA", "1", "Size")]
    [InlineData("string IG<int>.Name() { return \"for int\"; }", "IG", "int", "Name")]
    [InlineData("string IG<List<string>>.Name() { return \"\"; }", "IG", "List<string>", "Name")]
    [InlineData("string IPair<int, string>.Name() { return \"\"; }", "IPair", "int, string", "Name")]
    [InlineData("int ISized.Size() { return 3; }", "ISized", "", "Size")]
    [InlineData("T IPick.Pick<T>(T value) { return value; }", "IPick", "", "Pick")]
    [InlineData("async Task<int> IWork.Run() { return 1; }", "IWork", "", "Run")]
    public void AQualifiedMethodNamesItsClosingAndKeepsItsName(string member, string abstractName, string arguments, string name)
    {
        var root = Parse(member);
        var method = Assert.Single(Descendants(root).OfType<Generated.MethodDeclarationNode>());

        Assert.NotNull(method.Closing);
        Assert.Equal(abstractName, method.Closing.AbstractName.Lexeme);
        Assert.Equal(arguments.Length > 0, method.Closing.AbstractTypeArgs is not null);
        Assert.Equal(name, method.Name.Lexeme);
        Assert.Contains(arguments.Length > 0 ? $"{abstractName}<{arguments}>.{name}" : $"{abstractName}.{name}", MistPrettyPrinter.Print(root), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("int IP.Count { get; set; }", "IP", "Count")]
    [InlineData("string IP<int>.Label { get { return label; } set { label = value; } }", "IP", "Label")]
    public void AQualifiedBlockPropertyNamesItsClosing(string member, string abstractName, string name)
    {
        var property = Assert.Single(Descendants(Parse(member)).OfType<Generated.BlockPropertyPropertyDeclarationNode>());

        Assert.Equal(abstractName, property.Closing?.AbstractName.Lexeme);
        Assert.Equal(name, property.Name.Lexeme);
    }

    [Fact]
    public void AQualifiedExpressionPropertyNamesItsClosing()
    {
        var root = Parse("int IP<2>.Count => 3;");
        var property = Assert.Single(Descendants(root).OfType<Generated.ExpressionBodiedPropertyPropertyDeclarationNode>());

        Assert.Equal("IP", property.Closing?.AbstractName.Lexeme);
        Assert.NotNull(property.Closing?.AbstractTypeArgs);
        Assert.Equal("Count", property.Name.Lexeme);
        Assert.Contains("IP<2>.Count", MistPrettyPrinter.Print(root), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public int Size() { return 17; }")]
    [InlineData("public List<int> Size() { return []; }")]
    [InlineData("public int Count { get; set; }")]
    [InlineData("public int Count => 3;")]
    [InlineData("public System.Int32 Size() { return 17; }")]
    public void AnUnqualifiedMemberHasNoClosing(string member)
    {
        var nodes = Descendants(Parse(member)).ToList();

        Assert.Empty(nodes.OfType<Generated.ClosingQualifierNode>());
        _ = Assert.Single(nodes, node => node is Generated.MethodDeclarationNode or Generated.PropertyDeclarationNode);
    }

    [Theory]
    [InlineData("int IA<1>.Size() { return 17; }")]
    [InlineData("string IG<List<string>>.Name() { return \"\"; }")]
    [InlineData("T IPick.Pick<T>(T value) { return value; }")]
    [InlineData("int IP.Count { get; set; }")]
    [InlineData("int IP<2>.Count => 3;")]
    public void PrintingAQualifiedMemberAndParsingItBackIsTheSameTree(string member)
    {
        var first = Parse(member);
        var printed = MistPrettyPrinter.Print(first);
        var diagnostics = new DiagnosticBag();
        var second = new MistParser().Parse(new MistLexer().Lex(new SourceText("printed.mist", printed), diagnostics), diagnostics).Root;

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.NotNull(second);
        Assert.Equal(Shape(first), Shape(second));
        Assert.Equal(Qualifiers(first), Qualifiers(second));
    }

    private static string Qualifiers(Storm.Runtime.SyntaxNode node)
    {
        return string.Join(";", Descendants(node).OfType<Generated.ClosingQualifierNode>().Select(closing => closing.AbstractName.Lexeme));
    }

    private static string Shape(Storm.Runtime.SyntaxNode node)
    {
        return $"{node.GetType().Name}({string.Join(",", node.Children().Where(child => child is not null).Select(Shape))})";
    }

    private static Storm.Runtime.SyntaxNode Parse(string member)
    {
        var source = new SourceText("probe.mist", $"public class Probe : IA<1> {{ {member} }}");
        var diagnostics = new DiagnosticBag();
        var result = new MistParser().Parse(new MistLexer().Lex(source, diagnostics), diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.NotNull(result.Root);
        return result.Root;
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
}
using Mist.Generated;
using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "3")]
public sealed class ExpressionFormPrintingTests
{
    [Fact]
    public void AnExpressionBodiedInitAccessorPrintsBackAsOne()
    {
        const string source = "class Probe { public int Count { get; private init => Store(value); } }";

        var printed = MistPrettyPrinter.Print(ParsedSyntax.ParseFileOrFail(source, "probe.mist"), source);
        var accessor = Assert.Single(Descendants(ParsedSyntax.ParseFileOrFail(printed, "probe.mist")).OfType<ExpressionInitAccessorAccessorDeclarationNode>());

        Assert.Contains("private init => Store(value);", printed, StringComparison.Ordinal);
        _ = Assert.IsType<PrivateModifierModifierNode>(accessor.AccessorModifier);
    }

    [Theory]
    [InlineData("i = 0", "i < 3")]
    [InlineData("Reset()", "")]
    public void AnExpressionForInitializerPrintsInTheInitializerSlot(string initializer, string condition)
    {
        var source = $"class Probe {{ void Run() {{ for({initializer}; {condition}; i = i + 1) {{ }} }} }}";

        var printed = MistPrettyPrinter.Print(ParsedSyntax.ParseFileOrFail(source, "probe.mist"), source);
        var loop = Assert.Single(Descendants(ParsedSyntax.ParseFileOrFail(printed, "probe.mist")).OfType<ForStatementNode>());

        Assert.Contains($"for ({initializer}; {condition}; i = i + 1)", printed, StringComparison.Ordinal);
        _ = Assert.IsType<ForInitializerExpressionForInitializerNode>(loop.Initializer);
        Assert.Equal(condition.Length == 0, loop.Condition is null);
    }

    private static IEnumerable<Storm.Runtime.SyntaxNode> Descendants(Storm.Runtime.SyntaxNode node)
    {
        foreach(var child in node.Children().Where(child => child is not null))
        {
            yield return child;

            foreach(var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }
}
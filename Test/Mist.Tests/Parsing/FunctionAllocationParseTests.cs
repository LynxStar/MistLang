using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class FunctionAllocationParseTests
{
    [Theory]
    [InlineData("new func<int, int>[2]")]
    [InlineData("new func<void>[Size()]")]
    [InlineData("stackalloc func<int, int>[2]")]
    [InlineData("stackalloc func<void>[Size()]")]
    public void SourceToAstToPrettyPrinter_FunctionElementsKeepTheAllocationSize(string allocation)
    {
        var source = $"class Probe {{ void Run() {{ var items = {allocation}; }} }}";
        var first = ParsedSyntax.ParseFileOrFail(source, "probe.mist");
        var printed = MistPrettyPrinter.Print(first, source);
        var second = ParsedSyntax.ParseFileOrFail(printed, "probe.mist");

        Assert.Contains(allocation, printed, StringComparison.Ordinal);
        Assert.Equal(Shape(first), Shape(second));
    }

    private static string Shape(Storm.Runtime.SyntaxNode node)
    {
        return $"{node.GetType().Name}({string.Join(",", node.Children().Where(child => child is not null).Select(Shape))})";
    }
}
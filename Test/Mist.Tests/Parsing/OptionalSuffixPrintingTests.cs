using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "3")]
public sealed class OptionalSuffixPrintingTests
{
    [Theory]
    [InlineData("int?")]
    [InlineData("int[]?")]
    [InlineData("int[3]?")]
    [InlineData("Widget?")]
    [InlineData("List<int>?")]
    [InlineData("Widget[]?")]
    [InlineData("Box<int>.Wrapper?")]
    [InlineData("Box<int>.Wrapper[]?")]
    [InlineData("func<int, int>?")]
    [InlineData("(func<int, int>)?")]
    [InlineData("int? | string")]
    public void TheOptionalSuffixSurvivesPrinting(string type)
    {
        var source = $"class Probe {{ void Run({type} value) {{ }} }}";

        var printed = MistPrettyPrinter.Print(ParsedSyntax.ParseFileOrFail(source, "probe.mist"), source);

        Assert.Contains($"({type} value)", printed, StringComparison.Ordinal);
    }

}
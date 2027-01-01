using Mist.Generated;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class KeywordCreationParsingTests
{
    [Theory]
    [InlineData("new string ( 'a' , 3 )")]
    [InlineData("new string ( \"ab\" . ToCharArray ( ) )")]
    [InlineData("new int ( )")]
    [InlineData("new bool ( )")]
    [InlineData("new char ( )")]
    [InlineData("new decimal ( 1 )")]
    public void AKeywordConstructorCapturesItsArguments(string text)
    {
        var node = CreationParsing.Parse(text);

        Assert.Equal("PrimitiveObjectCreationExpressionPrimaryNode", node.GetType().Name);
        _ = Assert.Single(CreationParsing.Descendants(node).OfType<PrimitiveTypeNode>());
        Assert.StartsWith($"var value = new {text.Split(' ')[1]}(", CreationParsing.Print(node), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new int [ 3 ]")]
    [InlineData("new string [ 3 ]")]
    [InlineData("new Box < int > [ 3 ]")]
    public void AKeywordConstructorDoesNotConsumeAnArrayCreation(string text)
    {
        var array = Assert.IsType<ArrayCreationExpressionPrimaryNode>(CreationParsing.Parse(text));

        _ = Assert.Single(CreationParsing.Descendants(array.Size).OfType<IntegerLiteralExpressionPrimaryNode>());
    }
}
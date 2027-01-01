using Mist.Generated;
using Mist.Tests.Helpers;

namespace Mist.Tests.Lexing;

[Trait("Tier", "2")]
public class AccessibilityKeywordTests
{
    [Fact]
    public void Public_LexesAsKeywordToken()
    {
        var tokens = LexedText.DefaultTokens("public", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.PUBLIC, tokens[0].Kind);
        Assert.Equal("public", tokens[0].Lexeme);
    }

    [Fact]
    public void Private_LexesAsKeywordToken()
    {
        var tokens = LexedText.DefaultTokens("private", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.PRIVATE, tokens[0].Kind);
        Assert.Equal("private", tokens[0].Lexeme);
    }

    [Fact]
    public void Protected_LexesAsKeywordToken()
    {
        var tokens = LexedText.DefaultTokens("protected", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.PROTECTED, tokens[0].Kind);
        Assert.Equal("protected", tokens[0].Lexeme);
    }

    [Fact]
    public void Internal_LexesAsKeywordToken()
    {
        var tokens = LexedText.DefaultTokens("internal", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.INTERNAL, tokens[0].Kind);
        Assert.Equal("internal", tokens[0].Lexeme);
    }

    [Fact]
    public void Sealed_LexesAsKeywordToken()
    {
        var tokens = LexedText.DefaultTokens("sealed", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.SEALED, tokens[0].Kind);
        Assert.Equal("sealed", tokens[0].Lexeme);
    }
}
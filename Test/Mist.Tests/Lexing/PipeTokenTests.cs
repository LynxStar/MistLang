using Mist.Generated;
using Mist.Tests.Helpers;

namespace Mist.Tests.Lexing;

[Trait("Tier", "2")]
public class PipeTokenTests
{
    [Fact]
    public void SinglePipe_ProducesPipeToken()
    {
        var tokens = LexedText.DefaultTokens("|", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.PIPE, tokens[0].Kind);
        Assert.Equal("|", tokens[0].Lexeme);
    }

    [Fact]
    public void DoublePipe_ProducesLogicalOrToken()
    {
        var tokens = LexedText.DefaultTokens("||", "test.mist");

        _ = Assert.Single(tokens);
        Assert.Equal((int)TokenKind.LOGICAL_OR, tokens[0].Kind);
        Assert.Equal("||", tokens[0].Lexeme);
    }

    [Fact]
    public void PipeSpacePipe_ProducesTwoPipeTokens()
    {
        var tokens = LexedText.DefaultTokens("| |", "test.mist");

        Assert.Equal(2, tokens.Count);
        Assert.Equal((int)TokenKind.PIPE, tokens[0].Kind);
        Assert.Equal("|", tokens[0].Lexeme);
        Assert.Equal((int)TokenKind.PIPE, tokens[1].Kind);
        Assert.Equal("|", tokens[1].Lexeme);
    }
}
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;

namespace Mist.Tests.Lexing;

[Trait("Tier", "1")]
public sealed class ExchangeTokenTests
{
    [Theory]
    [InlineData(":=:", TokenKind.COLON_EQUAL_COLON)]
    [InlineData(":=", TokenKind.COLON_EQUAL)]
    [InlineData("=:", TokenKind.EQUAL_COLON)]
    public void EachExchangeSpellingIsOneToken(string spelling, TokenKind kind)
    {
        Assert.Equal([TokenKind.IDENTIFIER, kind, TokenKind.IDENTIFIER], Kinds($"a{spelling}b"));
    }

    [Fact]
    public void LongerOperatorsKeepTheirOwnTokens()
    {
        Assert.Equal([TokenKind.IDENTIFIER, TokenKind.EQUAL_EQUAL, TokenKind.COLON, TokenKind.IDENTIFIER], Kinds("a==:b"));
        Assert.Equal([TokenKind.IDENTIFIER, TokenKind.SUCH_THAT, TokenKind.IDENTIFIER], Kinds("a=>b"));
    }

    [Fact]
    public void SeparatedCharactersStayAColonAndAnEqualsSign()
    {
        Assert.Equal([TokenKind.IDENTIFIER, TokenKind.COLON, TokenKind.EQUAL, TokenKind.IDENTIFIER], Kinds("a: =b"));
        Assert.Equal([TokenKind.IDENTIFIER, TokenKind.EQUAL, TokenKind.COLON, TokenKind.IDENTIFIER], Kinds("a= :b"));
    }

    private static TokenKind[] Kinds(string source)
    {
        var stream = new Mist.Lexing.MistLexer().Lex(new SourceText("tokens.mist", source), new DiagnosticBag());
        return [.. stream.DefaultChannelTokens.Where(token => token.Kind != (int)TokenKind.EndOfFile).Select(token => (TokenKind)token.Kind)];
    }
}
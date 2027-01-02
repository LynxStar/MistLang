using System.Collections.Immutable;
using Mist.Parsing;
using Storm.Runtime;
using TokenKind = Mist.Generated.TokenKind;

namespace Mist.Tests.Parsing;

[Trait("Tier", "1")]
public sealed class QualifiedNameTokensTests
{
    public static TheoryData<TokenKind[], int[]> Names => new()
    {
        { [TokenKind.USING, TokenKind.CLASS, TokenKind.SEMICOLON], [1] },
        { [TokenKind.NAMESPACE, TokenKind.IDENTIFIER, TokenKind.DOT, TokenKind.REF, TokenKind.DOT, TokenKind.IN, TokenKind.SEMICOLON], [3, 5] },
        { [TokenKind.USING, TokenKind.NAMESPACE, TokenKind.USING], [1, 2] },
        { [TokenKind.USING, TokenKind.IDENTIFIER, TokenKind.SEMICOLON, TokenKind.CLASS, TokenKind.IDENTIFIER], [] },
        { [TokenKind.USING, TokenKind.EQUAL, TokenKind.CLASS], [] },
        { [TokenKind.USING, TokenKind.INTEGER_LITERAL, TokenKind.CLASS], [] },
        { [TokenKind.USING, (TokenKind)100000, TokenKind.CLASS], [] },
        { [TokenKind.USING, TokenKind.SEMICOLON, TokenKind.USING, TokenKind.STATIC], [3] },
        { [TokenKind.CLASS, TokenKind.DOT, TokenKind.STRUCT], [] },
        { [], [] },
    };

    [Theory]
    [MemberData(nameof(Names))]
    public void OnlyKeywordsInsideAQualifiedNameBecomeIdentifiers(TokenKind[] kinds, int[] renamed)
    {
        var tokens = kinds.Select((kind, index) => Make(kind, index)).ToImmutableArray();

        var prepared = QualifiedNameTokens.Prepare(tokens);

        Assert.Equal(kinds.Select((kind, index) => renamed.Contains(index) ? TokenKind.IDENTIFIER : kind), prepared.Select(token => (TokenKind)token.Kind));
        Assert.Equal(renamed.Length == 0, prepared == tokens);
    }

    [Fact]
    public void AHiddenTokenNeitherEndsTheNameNorChangesAndARenamedOneKeepsEverythingElse()
    {
        ImmutableArray<Token> tokens = [Make(TokenKind.USING, 0), Make(TokenKind.CLASS, 1, TokenChannel.Hidden), Make(TokenKind.ENUM, 2)];

        var prepared = QualifiedNameTokens.Prepare(tokens);

        Assert.Equal(tokens[1], prepared[1]);
        var (before, after) = (tokens[2], prepared[2]);
        Assert.Equal(new Token((int)TokenKind.IDENTIFIER, before.Span, before.Start, before.End, before.Channel, before.Lexeme), after);
        Assert.Same(before.Lexeme, after.Lexeme);
        Assert.Equal((int)TokenKind.ENUM, before.Kind);
    }

    private static Token Make(TokenKind kind, int index, TokenChannel channel = TokenChannel.Default)
    {
        return new Token((int)kind, new SourceSpan(index * 10, 4), new LinePosition(index + 1, 2), new LinePosition(index + 1, 6), channel, $"lexeme{index}");
    }
}
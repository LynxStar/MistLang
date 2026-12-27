using Mist.Generated;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "1")]
public sealed class ParenthesizedElementTypeParsingTests
{
    [Theory]
    [InlineData("new ( int , int ) [ 2 ]", nameof(ArrayCreationExpressionPrimaryNode))]
    [InlineData("new ( int x , a y , int ) [ 2 ]", nameof(ArrayCreationExpressionPrimaryNode))]
    [InlineData("new ( int | a ) [ 2 ]", nameof(ArrayCreationExpressionPrimaryNode))]
    [InlineData("stackalloc ( int , int ) [ 2 ]", nameof(StackallocExpressionPrimaryNode))]
    [InlineData("new ( a , b )", nameof(TargetTypedNewExpressionPrimaryNode))]
    [InlineData("new ( 1 , 2 )", nameof(TargetTypedNewExpressionPrimaryNode))]
    public void ParenthesesAreAnElementTypeOnlyBeforeASize(string source, string expected)
    {
        var parts = source.Split(' ');
        var (tokens, diagnostics) = Tokens(source, parts);

        var parser = new MistParser();
        var primary = parser.ParsePrimary(tokens, diagnostics);

        Assert.Equal(expected, primary?.GetType().Name);
        Assert.Equal(parts.Length, parser.LastPosition);
        Assert.Empty(diagnostics.Entries);
    }

    [Fact]
    public void ASingleParenthesizedNameBeforeAnIndexStaysAnArgument()
    {
        const string source = "new ( a ) [ 0 ]";
        var (tokens, diagnostics) = Tokens(source, source.Split(' '));

        var parser = new MistParser();
        var postfix = Assert.IsType<PostfixNode>(parser.ParsePostfix(tokens, diagnostics));

        _ = Assert.IsType<TargetTypedNewExpressionPrimaryNode>(postfix.Target);
        _ = Assert.IsType<IndexSuffixPostfixSuffixNode>(Assert.Single(postfix.Suffix));
    }

    private static (TokenStream, DiagnosticBag) Tokens(string source, string[] parts)
    {
        var offset = 0;
        var tokens = new List<Token>();
        foreach(var text in parts)
        {
            tokens.Add(new Token((int)KindOf(text), new SourceSpan(offset, text.Length), new LinePosition(0, offset),
                new LinePosition(0, offset + text.Length), TokenChannel.Default, text));
            offset += text.Length + 1;
        }

        tokens.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(source.Length, 0), default, default, TokenChannel.Default, ""));
        return (new TokenStream(new SourceText("element.mist", source), [.. tokens]), new DiagnosticBag());
    }

    private static TokenKind KindOf(string text)
    {
        return text switch
        {
            "new" => TokenKind.NEW,
            "stackalloc" => TokenKind.STACKALLOC,
            "int" => TokenKind.INT,
            "(" => TokenKind.LEFT_PARENTHESIS,
            ")" => TokenKind.RIGHT_PARENTHESIS,
            "[" => TokenKind.LEFT_BRACKET,
            "]" => TokenKind.RIGHT_BRACKET,
            "," => TokenKind.COMMA,
            "|" => TokenKind.PIPE,
            _ when char.IsAsciiDigit(text[0]) => TokenKind.INTEGER_LITERAL,
            _ => TokenKind.IDENTIFIER,
        };
    }
}
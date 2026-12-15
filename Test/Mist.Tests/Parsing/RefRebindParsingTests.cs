using Mist.Generated;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "1")]
public sealed class RefRebindParsingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RebindingRequiresBothRefKeywords(bool sourceRef)
    {
        (TokenKind Kind, string Text)[] parts =
        [
            (TokenKind.REF, "ref"), (TokenKind.IDENTIFIER, "alias"), (TokenKind.EQUAL, "="),
            .. sourceRef ? new[] { (TokenKind.REF, "ref") } : [],
            (TokenKind.IDENTIFIER, "storage"), (TokenKind.SEMICOLON, ";"),
        ];
        var source = string.Join(" ", parts.Select(part => part.Text));
        var offset = 0;
        var tokens = new List<Token>();
        foreach(var (kind, text) in parts)
        {
            tokens.Add(new Token((int)kind, new SourceSpan(offset, text.Length), new LinePosition(0, offset),
                new LinePosition(0, offset + text.Length), TokenChannel.Default, text));
            offset += text.Length + 1;
        }

        tokens.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(source.Length, 0), default, default, TokenChannel.Default, ""));
        var diagnostics = new DiagnosticBag();
        var statement = MistParser.ParseStatement(new TokenStream(new SourceText("rebind.mist", source), [.. tokens]), diagnostics);

        if(!sourceRef)
        {
            Assert.IsNotType<RefRebindStatementStatementNode>(statement);
            return;
        }

        Assert.Empty(diagnostics.Entries);
        var rebind = Assert.IsType<RefRebindStatementStatementNode>(statement).RefRebind;
        Assert.Equal("alias", rebind.Name.Identifier.Lexeme);
        Assert.Equal("storage", source.Substring(rebind.Source.Span.Start, rebind.Source.Span.Length));
    }
}
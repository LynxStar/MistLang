using Mist.Common.Diagnostics;
using Mist.Generated;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using MistParser = Mist.Parsing.MistParser;
using SourceText = Mist.Common.Source.SourceText;
using TokenStream = Mist.Lexing.Contracts.TokenStream;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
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
            tokens.Add(new Token((int)kind, new SourceSpan(offset, text.Length), new LinePosition(1, offset + 1),
                new LinePosition(1, offset + text.Length + 1), TokenChannel.Default, text));
            offset += text.Length + 1;
        }

        var end = new LinePosition(1, source.Length + 1);
        tokens.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(source.Length, 0), end, end, TokenChannel.Default, ""));
        var diagnostics = new DiagnosticBag();
        var parsed = new MistParser().Parse(new TokenStream(new SourceText("rebind.mist", source), [.. tokens]), diagnostics);
        var root = Assert.IsType<CompilationUnitNode>(parsed.Root);

        if(!sourceRef)
        {
            Assert.Same(ParserDiagnostics.ParseIncomplete, Assert.Single(diagnostics.ToImmutableArray()).Descriptor);
            Assert.Empty(root.Items);
            return;
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        var statement = Assert.IsType<StatementItemTopLevelItemNode>(Assert.Single(root.Items)).Statement;
        var rebind = Assert.IsType<RefRebindStatementStatementNode>(statement).RefRebind;
        Assert.Equal("alias", rebind.Name.Identifier.Lexeme);
        Assert.Equal("storage", source.Substring(rebind.Source.Span.Start, rebind.Source.Span.Length));
    }
}
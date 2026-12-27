using System.Collections.Immutable;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class NamespaceGrammarTests
{
    [Fact]
    public void AFileScopedHeaderEndsTheFileScopedBodyAndRecoversInsideABlock()
    {
        const string text = "namespace A; namespace B { namespace C; } namespace D;";
        (TokenKind Kind, string Lexeme)[] parts =
        [
            (TokenKind.NAMESPACE, "namespace"), (TokenKind.IDENTIFIER, "A"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.NAMESPACE, "namespace"), (TokenKind.IDENTIFIER, "B"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.NAMESPACE, "namespace"), (TokenKind.IDENTIFIER, "C"), (TokenKind.SEMICOLON, ";"),
            (TokenKind.RIGHT_BRACE, "}"),
            (TokenKind.NAMESPACE, "namespace"), (TokenKind.IDENTIFIER, "D"), (TokenKind.SEMICOLON, ";"),
        ];
        var tokens = ImmutableArray.CreateBuilder<Token>(parts.Length);
        var offset = 0;
        foreach(var (kind, lexeme) in parts)
        {
            offset = text.IndexOf(lexeme, offset, StringComparison.Ordinal);
            tokens.Add(new Token((int)kind, new SourceSpan(offset, lexeme.Length),
                new LinePosition(1, offset + 1), new LinePosition(1, offset + lexeme.Length + 1),
                TokenChannel.Default, lexeme));
            offset += lexeme.Length;
        }

        var diagnostics = new DiagnosticBag();
        var parser = new MistParser();
        var parsed = parser.ParseCompilationUnit(new TokenStream(new SourceText("namespace.mist", text), tokens.MoveToImmutable()), diagnostics);

        Assert.Empty(diagnostics.Entries);
        Assert.Equal(parts.Length, parser.LastPosition);
        var unit = Assert.IsType<CompilationUnitNode>(parsed);
        Assert.Collection(unit.Items, first =>
        {
            var fileScoped = FileScoped(first);
            Assert.Equal("A", fileScoped.Name.IDENTIFIER.Lexeme);
            var nested = Assert.IsType<NamespaceNamespaceItemNamespaceBodyItemNode>(Assert.Single(fileScoped.Body));
            var block = Assert.IsType<BlockNamespaceNamespaceDeclarationNode>(nested.NamespaceDeclaration);
            Assert.Equal("B", block.Name.IDENTIFIER.Lexeme);
            var misplaced = Assert.IsType<MisplacedFileScopeNamespaceBodyItemNode>(Assert.Single(block.Body));
            Assert.Equal("namespace C;", text[misplaced.Span.Start..misplaced.Span.End]);
        }, second =>
        {
            var fileScoped = FileScoped(second);
            Assert.Empty(fileScoped.Body);
            Assert.Equal("namespace D;", text[fileScoped.Span.Start..fileScoped.Span.End]);
        });
    }

    private static FileScopedNamespaceNamespaceDeclarationNode FileScoped(TopLevelItemNode item)
    {
        return Assert.IsType<FileScopedNamespaceNamespaceDeclarationNode>(
            Assert.IsType<NamespaceItemTopLevelItemNode>(item).NamespaceDeclaration);
    }
}
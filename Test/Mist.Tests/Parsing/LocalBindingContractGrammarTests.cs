using System.Collections.Immutable;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class LocalBindingContractGrammarTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ATypedDeclarationPreservesItsNameTokenAndReadonlyModifier(bool discard, bool isReadonly)
    {
        var parts = new List<(TokenKind Kind, string Text)>();
        if(isReadonly)
        {
            parts.Add((TokenKind.READONLY, "readonly"));
        }

        var nameKind = discard ? TokenKind.DISCARD : TokenKind.IDENTIFIER;
        var name = discard ? "_" : "value";
        parts.AddRange([(TokenKind.INT, "int"), (nameKind, name), (TokenKind.EQUAL, "="),
            (TokenKind.INTEGER_LITERAL, "3"), (TokenKind.SEMICOLON, ";")]);
        var declaration = Assert.IsType<TypedVariableDeclarationVariableDeclarationStatementNode>(ParseDeclaration(parts));

        Assert.Equal((int)nameKind, declaration.Name.Kind);
        Assert.Equal(name, declaration.Name.Lexeme);
        Assert.Equal(isReadonly, declaration.ReadonlyModifier.HasValue);
        Assert.NotNull(declaration.Initializer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TypedReadonlyRefSpellingsProduceTheCompoundSpecifier(bool refFirst)
    {
        var declaration = Assert.IsType<TypedVariableDeclarationVariableDeclarationStatementNode>(
            ParseReadonlyRefDeclaration(refFirst, (TokenKind.INT, "int")));

        _ = Assert.IsType<ReadonlyRefSpecifierOwnershipSpecifierNode>(declaration.OwnershipSpecifier);
        Assert.Null(declaration.ReadonlyModifier);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InferredReadonlyRefSpellingsProduceTheCompoundSpecifier(bool refFirst)
    {
        var declaration = Assert.IsType<InferredVariableDeclarationVariableDeclarationStatementNode>(
            ParseReadonlyRefDeclaration(refFirst, (TokenKind.VAR, "var")));

        _ = Assert.IsType<ReadonlyRefSpecifierOwnershipSpecifierNode>(declaration.OwnershipSpecifier);
        Assert.Null(declaration.ReadonlyModifier);
    }

    private static VariableDeclarationStatementNode? ParseReadonlyRefDeclaration(bool refFirst, (TokenKind Kind, string Text) type)
    {
        var readonlyToken = (TokenKind.READONLY, "readonly");
        var refToken = (TokenKind.REF, "ref");
        return ParseDeclaration([
            refFirst ? refToken : readonlyToken, refFirst ? readonlyToken : refToken, type,
            (TokenKind.IDENTIFIER, "view"), (TokenKind.EQUAL, "="), (TokenKind.IDENTIFIER, "n"), (TokenKind.SEMICOLON, ";")]);
    }

    private static VariableDeclarationStatementNode? ParseDeclaration(IReadOnlyList<(TokenKind Kind, string Text)> parts)
    {
        var tokens = ImmutableArray.CreateBuilder<Token>();
        var offset = 0;
        foreach(var (kind, text) in parts)
        {
            tokens.Add(new Token((int)kind, new SourceSpan(offset, text.Length),
                new LinePosition(1, offset + 1), new LinePosition(1, offset + text.Length + 1),
                TokenChannel.Default, text));
            offset += text.Length + 1;
        }

        var source = new SourceText("local.mist", string.Join(" ", parts.Select(part => part.Text)));
        var diagnostics = new DiagnosticBag();
        var parser = new MistParser();
        var parsed = parser.ParseVariableDeclarationStatement(new TokenStream(source, tokens.ToImmutable()), diagnostics);

        Assert.Empty(diagnostics.Entries);
        Assert.Equal(parts.Count, parser.LastPosition);
        return parsed;
    }
}
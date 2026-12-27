using Mist.Generated;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "1")]
public sealed class ExchangeParsingTests
{
    [Theory]
    [InlineData(TokenKind.COLON_EQUAL_COLON, ":=:")]
    [InlineData(TokenKind.COLON_EQUAL, ":=")]
    public void ASwapOrATakeIsAStatementOverTwoOperands(TokenKind kind, string spelling)
    {
        var (tokens, diagnostics) = Tokens((TokenKind.IDENTIFIER, "a"), (kind, spelling), (TokenKind.IDENTIFIER, "b"), (TokenKind.SEMICOLON, ";"));

        var parser = new MistParser();
        var statement = Assert.IsType<ExchangeStatementStatementNode>(parser.ParseStatement(tokens, diagnostics));

        Assert.Equal(spelling, statement.Exchange.Operator.Lexeme);
        Assert.Equal("a", Identifier(statement.Exchange.Left));
        Assert.Equal("b", Identifier(statement.Exchange.Right));
        Assert.Empty(diagnostics.Entries);
    }

    [Fact]
    public void ATakeIntoAFieldPathKeepsThePathAsItsOperand()
    {
        var (tokens, diagnostics) = Tokens((TokenKind.IDENTIFIER, "a"), (TokenKind.COLON_EQUAL, ":="), (TokenKind.THIS, "this"), (TokenKind.DOT, "."),
            (TokenKind.IDENTIFIER, "head"), (TokenKind.SEMICOLON, ";"));

        var parser = new MistParser();
        var statement = Assert.IsType<ExchangeStatementStatementNode>(parser.ParseStatement(tokens, diagnostics));

        Assert.Equal(":=", statement.Exchange.Operator.Lexeme);
        Assert.Empty(diagnostics.Entries);
    }

    [Fact]
    public void ATakeDeclaresATypedLocal()
    {
        var (tokens, diagnostics) = Tokens((TokenKind.IDENTIFIER, "Node"), (TokenKind.QUESTION, "?"), (TokenKind.IDENTIFIER, "top"),
            (TokenKind.COLON_EQUAL, ":="), (TokenKind.IDENTIFIER, "head"), (TokenKind.SEMICOLON, ";"));

        var parser = new MistParser();
        var statement = Assert.IsType<TakeDeclarationStatementStatementNode>(parser.ParseStatement(tokens, diagnostics));

        var typed = Assert.IsType<TypedTakeDeclarationTakeDeclarationStatementNode>(statement.TakeDeclaration);
        Assert.Equal("top", typed.Name.Lexeme);
        Assert.Equal("head", Identifier(typed.Source));
        Assert.Empty(diagnostics.Entries);
    }

    [Fact]
    public void ATakeDeclaresAnInferredOwnedLocal()
    {
        var (tokens, diagnostics) = Tokens((TokenKind.OWNED, "owned"), (TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "top"),
            (TokenKind.COLON_EQUAL, ":="), (TokenKind.IDENTIFIER, "head"), (TokenKind.SEMICOLON, ";"));

        var parser = new MistParser();
        var statement = Assert.IsType<TakeDeclarationStatementStatementNode>(parser.ParseStatement(tokens, diagnostics));

        var inferred = Assert.IsType<InferredTakeDeclarationTakeDeclarationStatementNode>(statement.TakeDeclaration);
        Assert.NotNull(inferred.OwnershipSpecifier);
        Assert.Empty(diagnostics.Entries);
    }

    [Fact]
    public void AForInitializerDeclaresByATake()
    {
        var (tokens, diagnostics) = Tokens((TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "n"), (TokenKind.COLON_EQUAL, ":="), (TokenKind.IDENTIFIER, "head"));

        var parser = new MistParser();
        var inferred = Assert.IsType<ForInitializerInferredTakeForInitializerNode>(parser.ParseForInitializer(tokens, diagnostics));

        Assert.Equal("n", inferred.Name.Lexeme);
        Assert.Equal("head", Identifier(inferred.Source));
        Assert.Empty(diagnostics.Entries);
    }

    [Fact]
    public void AReplaceIsAnAssignmentThatAssociatesToTheRight()
    {
        var (tokens, diagnostics) = Tokens((TokenKind.IDENTIFIER, "old"), (TokenKind.EQUAL, "="), (TokenKind.IDENTIFIER, "s"),
            (TokenKind.EQUAL_COLON, "=:"), (TokenKind.IDENTIFIER, "v"));

        var parser = new MistParser();
        var assignment = Assert.IsType<AssignmentNode>(parser.ParseAssignment(tokens, diagnostics));

        var outer = Assert.NotNull(assignment.Group0);
        Assert.Equal("=", outer.Operator.Lexeme);
        var inner = Assert.NotNull(Assert.IsType<AssignmentFormExpressionNode>(outer.Value).Assignment.Group0);
        Assert.Equal("=:", inner.Operator.Lexeme);
        Assert.Empty(diagnostics.Entries);
        Assert.Equal(5, parser.LastPosition);
    }

    private static string? Identifier(SyntaxNode node)
    {
        return node is IdentifierExpressionPrimaryNode identifier
            ? identifier.Name.Lexeme
            : node.Children().Select(Identifier).FirstOrDefault(found => found is not null);
    }

    private static (TokenStream, DiagnosticBag) Tokens(params (TokenKind Kind, string Text)[] parts)
    {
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
        return (new TokenStream(new SourceText("exchange.mist", source), [.. tokens]), new DiagnosticBag());
    }
}
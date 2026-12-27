using Mist.Generated;
using Mist.Tests.Generators;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class NestedGenericCreationParsingTests
{
    [Theory]
    [InlineData("new O < int > . Deep ( )", "O<int>.Deep")]
    [InlineData("new Bf < 3 > . In ( )", "Bf<3>.In")]
    [InlineData("new ns . O < int > . Deep ( 1 ) { N = 2 }", "ns.O<int>.Deep")]
    [InlineData("new O < int > . Deep < string > ( )", "O<int>.Deep<string>")]
    [InlineData("new O < int > . Deep . Leaf ( )", "O<int>.Deep.Leaf")]
    [InlineData("new O < int > . Deep { N = 2 }", "O<int>.Deep")]
    [InlineData("new O < int > . Deep < string > . Leaf ( )", "O<int>.Deep<string>.Leaf")]
    [InlineData("new O < int > . Deep < string > . Leaf < bool > . Next < long > . Last { N = 2 }", "O<int>.Deep<string>.Leaf<bool>.Next<long>.Last")]
    public void AConstructorRetainsTheConstructedEnclosingType(string text, string expectedType)
    {
        var node = CreationParsing.Parse(text);

        Assert.True(node is ObjectCreationExpressionPrimaryNode or ObjectCreationExpressionNoArgsPrimaryNode);
        var nested = node is ObjectCreationExpressionPrimaryNode creation ? creation.Nested : ((ObjectCreationExpressionNoArgsPrimaryNode)node).Nested;
        Assert.NotNull(nested);
        Assert.NotEmpty(CreationParsing.Descendants(node).OfType<TypeArgumentListNode>());
        Assert.Contains($"new {expectedType}", CreationParsing.Print(node), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new Box ( )", typeof(ObjectCreationExpressionPrimaryNode))]
    [InlineData("new O . Deep ( )", typeof(ObjectCreationExpressionPrimaryNode))]
    [InlineData("new Box < int > ( )", typeof(ObjectCreationExpressionPrimaryNode))]
    [InlineData("new Box < int > ( 1 ) { N = 2 }", typeof(ObjectCreationExpressionPrimaryNode))]
    [InlineData("new Box < int > { N = 2 }", typeof(ObjectCreationExpressionNoArgsPrimaryNode))]
    [InlineData("new ( )", typeof(TargetTypedNewExpressionPrimaryNode))]
    [InlineData("new ( 1 ) { N = 2 }", typeof(TargetTypedNewExpressionPrimaryNode))]
    [InlineData("new { N = 2 }", typeof(AnonymousTypeExpressionPrimaryNode))]
    [InlineData("new int [ 3 ]", typeof(ArrayCreationExpressionPrimaryNode))]
    public void ExistingCreationsKeepTheirNodeKinds(string text, Type expected)
    {
        Assert.IsType(expected, CreationParsing.Parse(text));
    }

    [Fact]
    public void AnArrayCreationKeepsTheSizeAfterTheNestedElementType()
    {
        var node = Assert.IsType<ArrayCreationExpressionPrimaryNode>(
            CreationParsing.Parse("new O < int > . Deep < string > . Leaf [ 3 ]"));

        Assert.Contains("new O<int>.Deep<string>.Leaf[3]", CreationParsing.Print(node), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("O < int > . Deep", "O<int>.Deep")]
    [InlineData("O < int > . Deep < string > . Leaf", "O<int>.Deep<string>.Leaf")]
    [InlineData("ns . O < int > . Wrapper . Deep < string > . Leaf < bool > . Last", "ns.O<int>.Wrapper.Deep<string>.Leaf<bool>.Last")]
    public void AConstructedTypeLiteralRetainsEveryEnclosingSegment(string text, string expected)
    {
        var node = Assert.IsType<GenericTypeMemberAccessExpressionPrimaryNode>(CreationParsing.Parse(text));

        Assert.Contains(expected, CreationParsing.Print(node), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("O < int > . Deep < string > . Leaf < bool >", "O<int>.Deep<string>.Leaf<bool>")]
    [InlineData("O < int > . Deep < string > . Leaf [ ]", "O<int>.Deep<string>.Leaf[]")]
    [InlineData("O < int > . Deep < string > . Leaf < bool > [ ]", "O<int>.Deep<string>.Leaf<bool>[]")]
    public void AnExplicitTypeSuffixKeepsTheFullNestedTypeLiteral(string text, string expected)
    {
        var node = CreationParsing.Parse($"new Box ( {text} )");

        var literal = Assert.Single(CreationParsing.Descendants(node).OfType<TypeLiteralExpressionPrimaryNode>());
        Assert.Contains(expected, CreationParsing.Print(literal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("O < int > . Read < bool > ( )", "O<int>.Read<bool>()")]
    [InlineData("O < int > . Deep < string > . Read < bool > ( )", "O<int>.Deep<string>.Read<bool>()")]
    public void AGenericCallKeepsItsReceiverAndMethodArguments(string text, string expected)
    {
        var node = Assert.IsType<GenericTypeMethodCallExpressionPrimaryNode>(CreationParsing.Parse(text));

        Assert.Contains(expected, CreationParsing.Print(node), StringComparison.Ordinal);
    }

    [Fact]
    public void ConstructorArgumentsKeepComparisonsAndTheirParentheses()
    {
        var node = Assert.IsType<ObjectCreationExpressionPrimaryNode>(CreationParsing.Parse("new Box ( ( a < b ) , x > ( y ) )"));

        Assert.Equal(2, node.Arguments!.GetAllExpressions().Length);
        var comparisons = CreationParsing.Descendants(node).OfType<RelationalComparisonRelationalNode>().Where(part => part.Group0.Length > 0).ToArray();
        Assert.Equal(new[] { "<", ">" }, comparisons.Select(part => Assert.Single(part.Group0).Operator.Lexeme));
        Assert.Equal(2, CreationParsing.Descendants(node).OfType<ParenthesizedExpressionPrimaryNode>().Count());
    }

    [Theory]
    [InlineData("O < int > . Value < a , b > [ ]")]
    [InlineData("O < int > . Deep < string > . Value < a , b > c")]
    public void AConstructedReceiverCanStillBeTheLeftOperandOfAComparison(string arguments)
    {
        var node = Assert.IsType<ObjectCreationExpressionPrimaryNode>(CreationParsing.Parse($"new Box ( {arguments} )"));

        Assert.Equal(2, node.Arguments!.GetAllExpressions().Length);
        var comparisons = CreationParsing.Descendants(node).OfType<RelationalComparisonRelationalNode>()
            .Where(part => part.Group0.Length > 0);
        Assert.Equal(new[] { "<", ">" }, comparisons.Select(part => Assert.Single(part.Group0).Operator.Lexeme));
    }
}

internal static class CreationParsing
{
    public static PrimaryNode Parse(string text)
    {
        var parts = text.Split(' ');
        var tokens = new List<Token>();
        var offset = 0;
        foreach(var part in parts)
        {
            var kind = part switch
            {
                "(" => TokenKind.LEFT_PARENTHESIS,
                ")" => TokenKind.RIGHT_PARENTHESIS,
                "[" => TokenKind.LEFT_BRACKET,
                "]" => TokenKind.RIGHT_BRACKET,
                "{" => TokenKind.LEFT_BRACE,
                "}" => TokenKind.RIGHT_BRACE,
                "<" => TokenKind.LESS_THAN,
                ">" => TokenKind.GREATER_THAN,
                "." => TokenKind.DOT,
                "," => TokenKind.COMMA,
                "=" => TokenKind.EQUAL,
                _ when char.IsDigit(part[0]) => TokenKind.INTEGER_LITERAL,
                _ when part[0] == '\'' => TokenKind.CHAR_LITERAL,
                _ when part[0] == '"' => TokenKind.STRING_LITERAL,
                _ when part == part.ToLowerInvariant() && Enum.TryParse<TokenKind>(part.ToUpperInvariant(), out var keyword) => keyword,
                _ => TokenKind.IDENTIFIER,
            };
            tokens.Add(new Token((int)kind, new SourceSpan(offset, part.Length), new LinePosition(0, offset),
                new LinePosition(0, offset + part.Length), TokenChannel.Default, part));
            offset += part.Length + 1;
        }

        tokens.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(text.Length, 0), default, default, TokenChannel.Default, ""));
        var diagnostics = new DiagnosticBag();
        var parser = new MistParser();
        var node = parser.ParsePrimary(new TokenStream(new SourceText("creation.mist", text), [.. tokens]), diagnostics);

        Assert.Empty(diagnostics.Entries);
        Assert.Equal(parts.Length, parser.LastPosition);
        return Assert.IsAssignableFrom<PrimaryNode>(node);
    }

    public static string Print(PrimaryNode node)
    {
        var program = new CompilationUnitNode
        {
            Items =
            [
                new StatementItemTopLevelItemNode
                {
                    Statement = new VariableDeclarationStatementStatementNode
                    {
                        VariableDeclaration = new InferredVariableDeclarationVariableDeclarationStatementNode
                        {
                            Name = MistTypeGenerator.MakeToken("value"),
                            Initializer = MistAstGenerator.WrapPrimary(node),
                        },
                    },
                },
            ],
        };
        return Mist.Parsing.MistPrettyPrinter.Print(program);
    }

    public static IEnumerable<SyntaxNode> Descendants(SyntaxNode node)
    {
        return node.Children().Where(child => child is not null).SelectMany(child => Descendants(child).Prepend(child));
    }
}
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Grammar = Mist.Parsing.Grammar;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Helpers;

internal static class ParsedSyntax
{
    public static StatementNode Statement(string text)
    {
        return Parse(text, MistParser.WithPositions.ParseStatement);
    }

    public static BlockNode Block(string text)
    {
        return Assert.IsType<BlockStatementStatementNode>(Statement(text)).BlockStatement;
    }

    public static ExpressionNode Expression(string text)
    {
        return Parse(text, MistParser.WithPositions.ParseExpression);
    }

    public static PrimaryNode Primary(string text)
    {
        return Parse(text, MistParser.WithPositions.ParsePrimary);
    }

    public static IdentifierExpressionPrimaryNode Identifier(string text)
    {
        return Assert.IsType<IdentifierExpressionPrimaryNode>(Primary(text));
    }

    public static TypeReferenceNode TypeReference(string text)
    {
        return Parse(text, MistParser.WithPositions.ParseTypeReference);
    }

    public static PostfixNode Postfix(string text)
    {
        return Parse(text, MistParser.WithPositions.ParsePostfix);
    }

    public static PostfixNode StatementPostfix(string text)
    {
        var statement = Parse(text, MistParser.WithPositions.ParseExpressionStatement);
        var logicalOr = statement.Expression.AsAssignment().Target.Left;
        var logicalAnd = logicalOr.Left;
        var equality = logicalAnd.Left;
        var relational = (RelationalComparisonRelationalNode)equality.Left;
        var additive = relational.Left.Left.Left.Left.Left;
        var multiplicative = additive.Left;
        var operand = multiplicative.Left.UnwrapRange();
        return Assert.IsType<PostfixExpressionUnaryNode>(operand).Primary;
    }

    public static T Parse<T>(string text, Grammar.Rule<T> rule) where T : SyntaxNode
    {
        return Parse(text, rule, "fragment.mist");
    }

    public static T Parse<T>(string text, Grammar.Rule<T> rule, string path) where T : SyntaxNode
    {
        return Parse(new SourceText(path, text), rule);
    }

    public static T Parse<T>(SourceText input, Grammar.Rule<T> rule) where T : SyntaxNode
    {
        var text = input.Contents;
        var source = new Storm.Runtime.SourceText(input.Path, text);
        var diagnostics = new Storm.Runtime.DiagnosticBag();
        var stream = MistLexer.Lex(source, diagnostics);
        var (node, end, farthest) = Grammar.Read(stream, rule, diagnostics);
        if(diagnostics.HasErrors)
        {
            Assert.Fail(string.Join(Environment.NewLine, diagnostics.Messages) + Environment.NewLine + text);
        }

        var tokens = stream.DefaultChannelTokens;
        if(node is null || end != tokens.Length - 1)
        {
            var token = tokens[Math.Min(farthest, tokens.Length - 1)];
            var found = token.Kind == (int)TokenKind.EndOfFile ? "end of file" : $"'{token.Lexeme}'";
            var message = DiagnosticRenderer.Render(ParserDiagnostics.ParseIncomplete, [new TextValue(found), new QuantityValue(token.Start.Line)]);
            Assert.Fail($"{message}{Environment.NewLine}{text}");
        }

        SetOrigin(node, new ParsedOrigin(input));
        return node;
    }

    private static void SetOrigin(SyntaxNode node, ParsedOrigin origin)
    {
        node.Origin = origin;
        foreach(var child in node.Children())
        {
            if(child is not null)
            {
                SetOrigin(child, origin);
            }
        }
    }
}
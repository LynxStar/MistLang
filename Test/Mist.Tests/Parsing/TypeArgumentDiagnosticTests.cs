using Mist.Common.Diagnostics;
using Mist.Generated;

using Storm.Runtime;

using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using MistParser = Mist.Parsing.MistParser;
using SourceText = Mist.Common.Source.SourceText;
using TokenStream = Mist.Lexing.Contracts.TokenStream;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class TypeArgumentDiagnosticTests
{
    [Theory]
    [InlineData("new", "binary")]
    [InlineData("new", "call")]
    [InlineData("new", "member call")]
    [InlineData("declaration", "binary")]
    [InlineData("declaration", "call")]
    [InlineData("declaration", "member call")]
    [InlineData("invocation", "binary")]
    [InlineData("invocation", "call")]
    [InlineData("invocation", "member call")]
    [InlineData("invocation with value arguments", "binary")]
    public void ExpressionsInTypeArgumentsReportWhereToNameAVariable(string site, string form)
    {
        (TokenKind Kind, string Text)[] expression = form switch
        {
            "binary" => [(TokenKind.IDENTIFIER, "n"), (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1")],
            "call" => [(TokenKind.IDENTIFIER, "Size"), (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")")],
            "member call" => [(TokenKind.IDENTIFIER, "source"), (TokenKind.DOT, "."), (TokenKind.IDENTIFIER, "Size"),
                (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.RIGHT_PARENTHESIS, ")")],
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        (TokenKind Kind, string Text)[] argument = [(TokenKind.LESS_THAN, "<"), .. expression, (TokenKind.GREATER_THAN, ">")];
        (TokenKind Kind, string Text)[] statement = site switch
        {
            "new" => [(TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "value"), (TokenKind.EQUAL, "="), (TokenKind.NEW, "new"),
                (TokenKind.IDENTIFIER, "Ring"), .. argument, (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")")],
            "declaration" => [(TokenKind.IDENTIFIER, "Ring"), .. argument, (TokenKind.IDENTIFIER, "value")],
            "invocation" => [(TokenKind.IDENTIFIER, "Use"), .. argument, (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.RIGHT_PARENTHESIS, ")")],
            "invocation with value arguments" => [(TokenKind.VAR, "var"), (TokenKind.IDENTIFIER, "value"), (TokenKind.EQUAL, "="),
                (TokenKind.IDENTIFIER, "Use"), .. argument, (TokenKind.LEFT_PARENTHESIS, "("), (TokenKind.INTEGER_LITERAL, "2"), (TokenKind.RIGHT_PARENTHESIS, ")")],
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };
        var stream = MethodBody([.. statement, (TokenKind.SEMICOLON, ";")]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        var finding = Assert.Single(diagnostics.Admitted);
        Assert.Same(ParserDiagnostics.ParseError, finding.Descriptor);
        Assert.Equal(PipelineStage.Parsing, finding.Stage);
        Assert.Equal("Expressions are not supported in dependent type argument positions. Use a literal value, a const reference or a name: give the value to a variable and name the variable.", finding.Message);
        var location = Assert.IsType<SourceRange>(finding.Location);
        Assert.Same(stream.Source, location.File.Text);
        Assert.Equal(stream.Source.Contents.IndexOf('<') + 2, location.Offset);
        Assert.Equal(string.Join(" ", expression.Select(token => token.Text)), stream.Source.Contents.Substring(location.Offset, location.Length));
    }

    [Fact]
    public void ComparisonsInSeparateCallArgumentsDoNotTriggerSlotRecovery()
    {
        var stream = MethodBody([
            (TokenKind.IDENTIFIER, "Use"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, "a"), (TokenKind.LESS_THAN, "<"), (TokenKind.IDENTIFIER, "b"),
            (TokenKind.PLUS, "+"), (TokenKind.INTEGER_LITERAL, "1"), (TokenKind.COMMA, ","),
            (TokenKind.IDENTIFIER, "c"), (TokenKind.GREATER_THAN, ">"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.IDENTIFIER, "d"), (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.RIGHT_PARENTHESIS, ")"),
            (TokenKind.SEMICOLON, ";"),
        ]);
        var diagnostics = new DiagnosticBag();

        _ = new MistParser().Parse(stream, diagnostics);

        Assert.Empty(diagnostics.Admitted);
    }

    private static TokenStream MethodBody((TokenKind Kind, string Text)[] statement)
    {
        (TokenKind Kind, string Text)[] parts =
        [
            (TokenKind.CLASS, "class"), (TokenKind.IDENTIFIER, "Program"), (TokenKind.LEFT_BRACE, "{"),
            (TokenKind.VOID, "void"), (TokenKind.IDENTIFIER, "Run"), (TokenKind.LEFT_PARENTHESIS, "("),
            (TokenKind.RIGHT_PARENTHESIS, ")"), (TokenKind.LEFT_BRACE, "{"), .. statement,
            (TokenKind.RIGHT_BRACE, "}"), (TokenKind.RIGHT_BRACE, "}"),
        ];
        var source = new SourceText("slot.mist", string.Join(" ", parts.Select(token => token.Text)));
        var built = new List<Token>();
        var offset = 0;
        foreach(var (kind, text) in parts)
        {
            built.Add(new Token((int)kind, new SourceSpan(offset, text.Length), new LinePosition(1, offset + 1),
                new LinePosition(1, offset + text.Length + 1), TokenChannel.Default, text));
            offset += text.Length + 1;
        }

        built.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(source.Contents.Length, 0), default, default, TokenChannel.Default, ""));
        return new TokenStream(source, [.. built]);
    }
}
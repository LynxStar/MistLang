using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Storm.Runtime;
using DiagnosticBag = Mist.Common.Diagnostics.DiagnosticBag;
using SourceSpan = Storm.Runtime.SourceSpan;
using SourceText = Mist.Common.Source.SourceText;
using TokenStream = Mist.Lexing.Contracts.TokenStream;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class ParseIncompleteLocationTests
{
    [Theory]
    [InlineData("foreach ( char w in input )\n{\n var cost += 1 ;\n}", 3, 11, "Unexpected '+=' at line 3.")]
    [InlineData("class A\n{\n void M ( )\n {\n var cost += 1 ;\n }\n}", 5, 11, "Unexpected '+=' at line 5.")]
    [InlineData("class A { }\n}", 2, 1, "Unexpected '}' at line 2.")]
    [InlineData("class A\n{", 2, 2, "Unexpected end of file at line 2.")]
    public void ParseIncompleteNamesAndPointsAtTheDeepestTokenNoAlternativeAccepted(string text, int line, int column, string opening)
    {
        var diagnostics = new DiagnosticBag();

        _ = new Mist.Parsing.MistParser().Parse(Tokens(text), diagnostics);

        var incomplete = Assert.Single(diagnostics.ToImmutableArray(), diagnostic => diagnostic.Descriptor == ParserDiagnostics.ParseIncomplete);
        var start = incomplete.Position().Start;
        Assert.Equal((line, column), (start.Line, start.Column));
        Assert.StartsWith(opening, incomplete.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AfterALoneCarriageReturnTheMessageAndLocationAgree()
    {
        var source = new SourceText("parse-incomplete.mist", "\r}");
        var diagnostics = new DiagnosticBag();
        var tokens = new Mist.Lexing.MistLexer().Lex(source, diagnostics);

        _ = new Mist.Parsing.MistParser().Parse(tokens, diagnostics);

        var incomplete = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(ParserDiagnostics.ParseIncomplete, incomplete.Descriptor);
        var start = incomplete.Position().Start;
        Assert.Equal((2, 1), (start.Line, start.Column));
        Assert.StartsWith("Unexpected '}' at line 2.", incomplete.Message, StringComparison.Ordinal);
    }

    private static TokenStream Tokens(string text)
    {
        var tokens = ImmutableArray.CreateBuilder<Token>();
        var offset = 0;
        var lines = text.Split('\n');
        for(var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var column = 1;
            foreach(var part in lines[lineIndex].Split(' '))
            {
                if(part.Length > 0)
                {
                    tokens.Add(new Token((int)Kind(part), new SourceSpan(offset, part.Length), new LinePosition(lineIndex + 1, column),
                        new LinePosition(lineIndex + 1, column + part.Length), TokenChannel.Default, part));
                }

                offset += part.Length + 1;
                column += part.Length + 1;
            }
        }

        var end = new LinePosition(lines.Length, lines[^1].Length + 1);
        tokens.Add(new Token((int)TokenKind.EndOfFile, new SourceSpan(text.Length, 0), end, end, TokenChannel.Default, ""));

        return new TokenStream(new SourceText("parse-incomplete.mist", text), tokens.ToImmutable());
    }

    private static TokenKind Kind(string part)
    {
        return part switch
        {
            "foreach" => TokenKind.FOREACH,
            "char" => TokenKind.CHAR,
            "in" => TokenKind.IN,
            "class" => TokenKind.CLASS,
            "void" => TokenKind.VOID,
            "var" => TokenKind.VAR,
            "+=" => TokenKind.PLUS_EQUAL,
            "1" => TokenKind.INTEGER_LITERAL,
            "(" => TokenKind.LEFT_PARENTHESIS,
            ")" => TokenKind.RIGHT_PARENTHESIS,
            "{" => TokenKind.LEFT_BRACE,
            "}" => TokenKind.RIGHT_BRACE,
            ";" => TokenKind.SEMICOLON,
            _ => TokenKind.IDENTIFIER,
        };
    }
}
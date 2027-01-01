using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Lexing;
using Mist.Lexing.Contracts;
using Token = Storm.Runtime.Token;
using TokenKind = Mist.Generated.TokenKind;

namespace Mist.Tests.Helpers;

internal static class LexedText
{
    public static TokenStream Scan(SourceText source, DiagnosticBag diagnostics)
    {
        ILexer lexer = new MistLexer();
        return lexer.Lex(source, diagnostics);
    }

    public static IReadOnlyList<Token> DefaultTokens(string text, string path)
    {
        return Scan(new SourceText(path, text), new DiagnosticBag()).DefaultChannelTokens
            .Where(token => token.Kind != (int)TokenKind.EndOfFile)
            .ToList();
    }
}
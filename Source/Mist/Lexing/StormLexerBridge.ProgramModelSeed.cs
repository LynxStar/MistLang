using System.Collections.Immutable;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Lexing;

internal interface IStormLexerSink
{
    void Range(string message, Token token);
    void Fallback(string message, string path, int? offset);
}

internal static class StormLexerBridge
{
    public static ImmutableArray<Token> Lex(string path, string contents, IStormLexerSink sink)
    {
        var source = new SourceText(path, contents);
        var diagnostics = new DiagnosticBag();
        var tokens = Generated.MistLexer.Lex(source, diagnostics).AllTokens;
        foreach(var entry in diagnostics.Entries)
        {
            Report(path, contents, entry, tokens, sink);
        }

        return tokens;
    }

    public static void Report(string path, string contents, DiagnosticEntry entry, ImmutableArray<Token> tokens, IStormLexerSink sink)
    {
        var entryPath = entry.FilePath ?? path;
        if(StringComparer.Ordinal.Equals(entryPath, path))
        {
            foreach(var token in tokens)
            {
                if(token.Kind == (int)TokenKind.Error && token.Start.Line == entry.Line && token.Start.Column == entry.Column)
                {
                    sink.Range(entry.Message, token);
                    return;
                }
            }
        }

        sink.Fallback(entry.Message, entryPath, Offset(path, contents, entryPath, entry.Line, entry.Column));
    }

    public static int? Offset(string path, string contents, string? entryPath, int line, int column)
    {
        if(line <= 0 || column <= 0 || !StringComparer.Ordinal.Equals(entryPath ?? path, path))
        {
            return null;
        }

        var offset = 0;
        for(var remaining = line - 1; remaining > 0; remaining--)
        {
            offset = contents.IndexOf('\n', offset);
            if(offset < 0)
            {
                return null;
            }

            offset++;
        }

        offset += column - 1;
        if(offset > contents.Length)
        {
            return null;
        }

        return offset;
    }
}
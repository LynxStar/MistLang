using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Common.Source;

namespace Mist.Lexing;

internal sealed class StormLexerDiagnostics(SourceText source, DiagnosticBag diagnostics) : IStormLexerSink
{
    public static void Report(
        SourceText source, string message, string? entryPath, int line, int column,
        ImmutableArray<Storm.Runtime.Token> tokens, DiagnosticBag diagnostics)
    {
        var entry = new Storm.Runtime.DiagnosticEntry(message, entryPath, line, column);
        StormLexerBridge.Report(source.Path, source.Contents, entry, tokens, new StormLexerDiagnostics(source, diagnostics));
    }

    public void Range(string message, Storm.Runtime.Token token)
    {
        diagnostics.Admit(DiagnosticFactory.Create(
            LexerDiagnostics.LexError, new SourceRange(new SourceIdentity(source), token.Span.Start, token.Span.Length), diagnostics.Stage,
            [new TextValue(message)], frames: [new StormEntryFrame(token.Span.Start, token.Span.Length, token.Lexeme)]));
    }

    public void Fallback(string message, string path, int? offset)
    {
        diagnostics.ReportTyped(
            LexerDiagnostics.LexError, StormEntryLocation.Create(source, path, offset), new TextValue(message));
    }
}
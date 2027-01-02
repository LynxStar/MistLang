using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Lexing.Contracts;

namespace Mist.Lexing;

/// <summary>
/// Storm's lexer modes handle interpolated strings, so nothing here post-processes the tokens.
/// </summary>
public sealed class MistLexer : ILexer
{
    public TokenStream Lex(SourceText source, DiagnosticBag diagnostics)
    {
        diagnostics.Stage = PipelineStage.Lexing;
        var tokens = StormLexerBridge.Lex(source.Path, source.Contents, new StormLexerDiagnostics(source, diagnostics));
        return new TokenStream(source, tokens);
    }
}
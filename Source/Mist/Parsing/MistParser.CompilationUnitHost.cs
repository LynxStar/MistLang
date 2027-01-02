using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Lexing;
using TokenStream = Mist.Lexing.Contracts.TokenStream;

namespace Mist.Parsing;

public sealed partial class MistParser
{
    private sealed class CompilationUnitHost(TokenStream tokens, Storm.Runtime.TokenStream stream, DiagnosticBag diagnostics)
        : ICompilationUnitHost
    {
        private readonly TypeArgumentRecovery recovery = new(stream, tokens.Source, diagnostics);

        public void ReportEntry(Storm.Runtime.DiagnosticEntry entry)
        {
            diagnostics.ReportTyped(ParserDiagnostics.ParseError, StormEntryLocation.Of(tokens.Source, entry.FilePath, entry.Line, entry.Column), new TextValue(entry.Message));
        }

        public void ScanTokens(Storm.Runtime.TokenStream stream, Storm.Runtime.SyntaxNode? root)
        {
            // The PEG parser backtracks out of a failed `stackalloc T[n]` alternative and keeps only a
            // generic MIST0123, so a token scan reports the missing or empty size.
            DetectStackallocSizeErrors(stream, tokens.Source, diagnostics);
            DetectRemovedInterfaceKeyword(tokens, diagnostics);
            DetectRemovedTraitKeyword(tokens, diagnostics);
            DetectPropertyDefaultInAbstract(root, stream, tokens.Source, diagnostics);
        }

        public bool RecoverIncomplete(int farthest)
        {
            return recovery.ReportIncomplete(farthest);
        }

        public void ReportIncomplete(Storm.Runtime.Token token, string described)
        {
            diagnostics.ReportTyped(ParserDiagnostics.ParseIncomplete, TokenLocation(tokens.Source, token, point: true), new TextValue(described), new QuantityValue(token.Start.Line));
        }

        public void Validate(Storm.Runtime.SyntaxNode root)
        {
            ValidateSyntax(root, new ParsedOrigin(tokens.Source), diagnostics, recovery);
        }
    }
}
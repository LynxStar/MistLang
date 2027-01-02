using System.Collections.Immutable;
using Mist.Generated;
using Storm.Runtime;
using WithPositions = Mist.Generated.MistParser.WithPositions;

namespace Mist.Parsing;

internal interface ICompilationUnitHost
{
    void ReportEntry(DiagnosticEntry entry);

    void ScanTokens(TokenStream stream, SyntaxNode? root);

    bool RecoverIncomplete(int farthest);

    void ReportIncomplete(Token token, string described);

    void Validate(SyntaxNode root);
}

internal sealed class CompilationUnitParse(string path, string contents, ImmutableArray<Token> tokens)
{
    private readonly DiagnosticBag entries = new();
    private int end;
    private int farthest;

    public TokenStream Stream { get; } = new(new SourceText(path, contents), QualifiedNameTokens.Prepare(tokens));

    public SyntaxNode? Root { get; private set; }

    public void Read()
    {
        (Root, end, farthest) = WithPositions.ParseCompilationUnit(Stream, entries);
    }

    public void Report(ICompilationUnitHost host)
    {
        foreach(var entry in entries.Entries)
        {
            host.ReportEntry(entry);
        }

        host.ScanTokens(Stream, Root);

        if(Root is { } root)
        {
            ReportUnconsumed(host);
            host.Validate(root);
        }
    }

    private void ReportUnconsumed(ICompilationUnitHost host)
    {
        var visible = Stream.DefaultChannelTokens;
        // The CompilationUnit rule leaves the end-of-file token unconsumed, so it is not counted.
        var content = visible.Length > 0 && visible[^1].Kind == (int)TokenKind.EndOfFile ? visible.Length - 1 : visible.Length;
        if(end >= content)
        {
            return;
        }

        var deepest = Math.Min(farthest, visible.Length - 1);
        if(!host.RecoverIncomplete(deepest))
        {
            var token = visible[deepest];
            host.ReportIncomplete(token, token.Kind == (int)TokenKind.EndOfFile ? "end of file" : $"'{token.Lexeme}'");
        }
    }
}
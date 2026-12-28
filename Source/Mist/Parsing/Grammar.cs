using Storm.Runtime;

namespace Mist.Parsing;

internal static class Grammar
{
    public static (T? Root, int End, int Farthest) Read<T>(
        TokenStream stream, Func<TokenStream, DiagnosticBag, T?> rule, DiagnosticBag? diagnostics = null)
        where T : SyntaxNode
    {
        var root = rule(stream, diagnostics ?? new DiagnosticBag());
        return (root, Generated.MistParser.LastPosition, Generated.MistParser.FarthestPosition);
    }

    public static (T? Root, int End, int Farthest) ReadAt<T>(
        TokenStream stream, int start, Func<TokenStream, DiagnosticBag, T?> rule, int? limit = null)
        where T : SyntaxNode
    {
        var tokens = stream.DefaultChannelTokens;
        var trial = new TokenStream(stream.Source, tokens[start..(limit ?? tokens.Length)]);
        var (root, end, farthest) = Read(trial, rule);
        return (root, start + end, start + farthest);
    }
}
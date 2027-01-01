using Storm.Runtime;

namespace Mist.Parsing;

internal static class Grammar
{
    public delegate (T? Root, int End, int Farthest) Rule<T>(TokenStream stream, DiagnosticBag diagnostics)
        where T : SyntaxNode;

    public static (T? Root, int End, int Farthest) Read<T>(
        TokenStream stream, Rule<T> rule, DiagnosticBag? diagnostics = null)
        where T : SyntaxNode
    {
        return rule(stream, diagnostics ?? new DiagnosticBag());
    }

    public static (T? Root, int End, int Farthest) ReadAt<T>(
        TokenStream stream, int start, Rule<T> rule, int? limit = null)
        where T : SyntaxNode
    {
        var tokens = stream.DefaultChannelTokens;
        var trial = new TokenStream(stream.Source, tokens[start..(limit ?? tokens.Length)]);
        var (root, end, farthest) = Read(trial, rule);
        return (root, start + end, start + farthest);
    }
}
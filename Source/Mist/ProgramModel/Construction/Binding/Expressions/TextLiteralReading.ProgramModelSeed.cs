using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface ITextLiteralSite
{
    IFailureValue String(SyntaxNode node, string body);
    IFailureValue Regex(SyntaxNode node, string body, IMistType? target);
}

internal static class TextLiteralReading
{
    private static readonly string nel = Convert.ToString(Convert.ToChar(0x85));
    private static readonly string lineSeparator = Convert.ToString(Convert.ToChar(0x2028));
    private static readonly string paragraphSeparator = Convert.ToString(Convert.ToChar(0x2029));

    public static string Body(string lexeme)
    {
        if(lexeme.Length >= 2)
        {
            return lexeme[1..^1];
        }

        return lexeme;
    }

    public static bool IsRegex(IMistType subject)
    {
        return subject.FullyQualifiedName == "Standard.Regex";
    }

    public static IFailureValue BindString(SyntaxNode node, string lexeme, IMistType? target, ITextLiteralSite site)
    {
        var body = Body(lexeme);
        if(target is IMistType expected && IsRegex(expected))
        {
            return site.Regex(node, body, expected);
        }

        return site.String(node, body);
    }

    public static string? RegexBody(object? literalValue, IMistType target)
    {
        if(literalValue is string body && IsRegex(target))
        {
            return body;
        }

        return null;
    }

    public static IFailureValue BindRegex(SyntaxNode node, string lexeme, ITextLiteralSite site)
    {
        return site.Regex(node, Quoted(Body(lexeme)), null);
    }

    public static string Quoted(string raw)
    {
        return raw.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n")
            .Replace(nel, "\\u0085").Replace(lineSeparator, "\\u2028").Replace(paragraphSeparator, "\\u2029");
    }
}
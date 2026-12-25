using System.Text;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Parsing;

/// <summary>
/// Reads the AST alone, with no semantic model. Idempotent: print(parse(print(ast))) == print(ast) (R12.4).
/// </summary>
public sealed partial class MistPrettyPrinter
{
    private readonly StringBuilder sb = new();
    private int indentLevel;
    private const string IndentUnit = "    ";
    private readonly string? sourceText;
    private readonly bool inline;

    private MistPrettyPrinter(string? sourceText = null, bool inline = false)
    {
        this.sourceText = sourceText;
        this.inline = inline;
    }

    public static string Print(SyntaxNode ast)
    {
        var printer = new MistPrettyPrinter();
        printer.Visit(ast);
        return printer.sb.ToString();
    }

    /// <summary>
    /// Takes qualified names verbatim from <paramref name="sourceText"/> by span, for an AST the parser produced.
    /// </summary>
    public static string Print(SyntaxNode ast, string sourceText)
    {
        var printer = new MistPrettyPrinter(sourceText);
        printer.Visit(ast);
        return printer.sb.ToString();
    }

    private void Visit(SyntaxNode node)
    {
        switch(node)
        {
            case CompilationUnitNode cu:
                EmitCompilationUnit(cu);
                break;
            default:
                break;
        }
    }

    private void AppendLine(string text = "")
    {
        if(inline)
        {
            if(text.Length > 0)
            {
                if(sb.Length > 0)
                {
                    _ = sb.Append(' ');
                }

                _ = sb.Append(text);
            }

            return;
        }

        if(string.IsNullOrEmpty(text))
        {
            _ = sb.AppendLine();
        }
        else
        {
            for(var i = 0; i < indentLevel; i++)
            {
                _ = sb.Append(IndentUnit);
            }

            _ = sb.AppendLine(text);
        }
    }
}
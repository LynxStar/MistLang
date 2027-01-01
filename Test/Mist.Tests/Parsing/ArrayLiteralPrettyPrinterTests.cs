// Feature: array-literals
// **Validates: Requirements 9.1, 9.2, 9.3**

using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Lexing.Contracts;
using Mist.Parsing;
using Mist.Parsing.Contracts;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class ArrayLiteralPrettyPrinterTests
{
    private static readonly ILexer Lexer = new Mist.Lexing.MistLexer();
    private static readonly IParser Parser = new Mist.Parsing.MistParser();

    private static CompilationUnitNode ParseOrFail(string source)
    {
        var sourceText = new Mist.Common.Source.SourceText("test.mist", source);
        var bag = new DiagnosticBag();
        var tokens = Lexer.Lex(sourceText, bag);
        var result = Parser.Parse(tokens, bag);

        var errors = bag.ToImmutableArray()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        Assert.True(errors.Count == 0,
            $"Unexpected parse errors:\n  {string.Join("\n  ", errors.Select(e => e.Message))}\nSource:\n{source}");

        return Assert.IsType<CompilationUnitNode>(result.Root);
    }

    private static string PrettyPrint(string source)
    {
        var cu = ParseOrFail(source);
        return MistPrettyPrinter.Print(cu, source);
    }

    [Theory]
    [InlineData("""
        class Test {
          void Run() {
            var x = [1, 2, 3];
          }
        }
        """, "[1, 2, 3]")]
    [InlineData("""
        class Test {
          void Run() {
            var x = [[1, 2], [3, 4]];
          }
        }
        """, "[[1, 2], [3, 4]]")]
    [InlineData("""
        class Test {
          void Run() {
            int[] x = [];
          }
        }
        """, "[]")]
    [InlineData("""
        class Test {
          void Run() {
            int[] x = int[];
          }
        }
        """, "int[]")]
    public void ArraySyntax_PrettyPrintsAsExpected(string source, string expected)
    {
        var printed = PrettyPrint(source);

        Assert.Contains(expected, printed);
    }

    [Theory]
    [InlineData("""
        class Test {
          void Run() {
            var x = [1, 2, 3];
          }
        }
        """)]
    [InlineData("""
        class Test {
          void Run() {
            var x = [[1, 2], [3, 4]];
          }
        }
        """)]
    public void ArrayLiteral_RoundTripIsStable(string source)
    {
        var ast1 = ParseOrFail(source);
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParseOrFail(printed1);
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }
}
// Feature: array-literals
// **Validates: Requirements 9.1, 9.2, 9.3**

using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class ArrayLiteralPrettyPrinterTests
{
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
        var printed = ParsedSyntax.PrintFile(source, "test.mist");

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
        var ast1 = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }
}
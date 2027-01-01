// Feature: first-class-functions — Unit tests for pretty printer handling of `func<...>` type references
// **Validates: Requirements 13.1, 13.7**

using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class FuncTypeRefPrettyPrinterTests
{
    [Theory]
    [InlineData("""
        class Test {
          void Run(func<int, string> handler) {
          }
        }
        """, "func<int, string>")]
    [InlineData("""
        class Test {
          void Run(func<void> callback) {
          }
        }
        """, "func<void>")]
    [InlineData("""
        class Test {
          void Run(func<int, func<int, int>> curried) {
          }
        }
        """, "func<int, func<int, int>>")]
    [InlineData("""
        class Test {
          void Run(func<int, bool> | string value) {
          }
        }
        """, "func<int, bool> | string")]
    public void FuncType_PrettyPrintsLowercaseKeyword(string source, string expected)
    {
        var printed = ParsedSyntax.PrintFile(source, "test.mist");

        Assert.Contains(expected, printed);
    }

    [Fact]
    public void FuncType_RoundTripIsStable()
    {
        const string source = """
            class Test {
              void Run(func<int, string> handler) {
              }
            }
            """;

        var ast1 = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }
}
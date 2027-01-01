// Feature: storm-anonymous-groups -- round-trip pretty-printer coverage for
// same-precedence multi-operand binary chains (the Group0 lists on AdditiveNode,
// MultiplicativeNode, EqualityNode, and RelationalComparisonRelationalNode).

using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class BinaryChainPrettyPrinterRoundTripTests
{
    private static void AssertRoundTripStable(string source)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }

    [Theory]
    [InlineData("""
        class Test {
          void Run() {
            var r = 10 + 3 - 5;
          }
        }
        """, "10 + 3 - 5")]
    [InlineData("""
        class Test {
          void Run() {
            var z = 1 + 2 + 3 + 4;
          }
        }
        """, "1 + 2 + 3 + 4")]
    [InlineData("""
        class Test {
          void Run() {
            var m = 2 * 4 * 3;
          }
        }
        """, "2 * 4 * 3")]
    [InlineData("""
        class Test {
          void Run() {
            var e = 1 == 2 == 3;
          }
        }
        """, "1 == 2 == 3")]
    [InlineData("""
        class Test {
          void Run() {
            var c = 1 < 2 < 3;
          }
        }
        """, "1 < 2 < 3")]
    public void BinaryChain_PreservesAllOperands(string source, string expected)
    {
        var printed = ParsedSyntax.PrintFile(source, "test.mist");

        Assert.Contains(expected, printed);
    }

    [Fact]
    public void BinaryChains_RoundTripIsStable()
    {
        AssertRoundTripStable("""
            class Test {
              void Run() {
                var r = 10 + 3 - 5;
                var z = 1 + 2 + 3 + 4;
                var m = 2 * 4 * 3;
                var e = 1 == 2 == 3;
                var c = 1 < 2 < 3;
              }
            }
            """);
    }
}
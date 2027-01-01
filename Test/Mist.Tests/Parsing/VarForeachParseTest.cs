using Mist.Common.Diagnostics;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class VarForeachParseTest
{
    private static List<Diagnostic> ParseAndGetErrors(string source)
    {
        var (_, bag) = ParsedSyntax.ParseFile(source, "test.mist");

        return bag.ToImmutableArray()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
    }

    [Theory]
    [InlineData("""
        class Program {
            public static void Run() {
                var items = [1, 2, 3];
                foreach (var x in items) {
                    Console.WriteLine(x);
                }
            }
        }
        """)]
    [InlineData("""
        class Program {
            public static void Run() {
                var items = [1, 2, 3];
                foreach (int x in items) {
                    Console.WriteLine(x);
                }
            }
        }
        """)]
    public void Foreach_WithInferredOrExplicitType_ParsesCorrectly(string source)
    {
        var errors = ParseAndGetErrors(source);
        Assert.True(errors.Count == 0,
            $"Parse errors:\n  {string.Join("\n  ", errors.Select(e => $"{e.Number}: {e.Message}"))}");
    }
}
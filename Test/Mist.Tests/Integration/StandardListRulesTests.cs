using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "3")]
public sealed class StandardListRulesTests
{
    private const string Types = """
        public linear class Page { public Page() { } public void Drop() { } }
        public class Shelf
        {
            public static List<int> Last = new List<int>();
            public static void Keep(List<int> xs) { }
            public static void Take(owned List<Page> xs) { }
        }
        public class Stack : List<int> { }
        """;

    private static readonly string[] Promises = ["intrinsic ", "local ", "readonly ", "Target."];

    [Theory]
    [InlineData("var xs = new List<int>(); xs.Add(1); if (xs.Count > 0) { var a = xs[0]; }")]
    [InlineData("var xs = new List<int> { 1, 2 }; if (xs.Count > 1) { var a = xs[1]; }")]
    [InlineData("var xs = new List<int> { 1, 2 }; if (xs.Count > 1) { var a = xs[^1]; var b = xs[^2]; }")]
    [InlineData("var xs = new List<int> { 1 }; if (xs.Count > 0) { xs[^1] += 1; }")]
    [InlineData("var xs = new List<int> { 1 }; for (var i = 0; i < xs.Count; i += 1) { xs[i] += 1; }")]
    [InlineData("var xs = new List<int> { 1 }; local readonly int Peek() { if (xs.Count > 0) { return xs[0]; } return 0; } var a = Peek();")]
    [InlineData("var xs = new List<int>(); var ys = xs; var same = xs == ys && !(xs != ys);")]
    [InlineData("var stack = new Stack(); stack.Add(1); var held = stack.Count;")]
    [InlineData("var xs = new List<Page>(); xs.Add(new Page()); xs.RemoveAt(0); xs.Clear(); Shelf.Take(xs);")]
    public void TheRealListAdmits(string statements)
    {
        Assert.Empty(Errors(statements));
    }

    [Theory]
    [InlineData("var xs = new List<int>(); xs.Add(1); var a = xs[1];", "MIST0277")]
    [InlineData("var xs = new List<int> { 1 }; var a = xs[^1];", "MIST0277")]
    [InlineData("var xs = new List<int> { 1 }; if (xs.Count > 0) { var a = xs[^2]; }", "MIST0277")]
    [InlineData("var xs = new List<int> { 1 }; if (xs.Count > 0) { var a = xs[^0]; }", "MIST0277")]
    [InlineData("var xs = new List<int> { 1 }; if (xs.Count > 0) { xs.Clear(); var a = xs[^1]; }", "MIST0277")]
    [InlineData("var xs = new List<int> { 1 }; Shelf.Keep(xs); if (xs.Count > 0) { var a = xs[0]; }", "MIST0277")]
    [InlineData("var xs = new List<int> { 1 }; Shelf.Last = xs; local readonly int Peek() { if (xs.Count > 0) { return xs[0]; } return 0; } var a = Peek();", "MIST0277")]
    [InlineData("var xs = new List<Page>(); Shelf.Take(xs); var a = xs.Count;", "MIST0227")]
    public void TheRealListRefuses(string statements, string expected)
    {
        Assert.Equal(expected, Assert.Single(Errors(statements)));
    }

    [Fact]
    public void TheSourceListSampleRunsTheBodiesStandardShips()
    {
        var root = StdlibTestHelper.FindRepoRoot();
        var shipped = Bodies(Path.Combine(root, "Source", "Standard", "Experimental", "List.mist"));
        var sample = Bodies(Path.Combine(root, "samples", "SourceList", "List.mist"));

        Assert.NotEmpty(shipped);
        Assert.Equal(shipped, sample);
    }

    // A primitive the target supplies has no body in Standard, so its line there is left out.
    private static List<string> Bodies(string path)
    {
        return [.. File.ReadLines(path)
            .SkipWhile(line => !line.StartsWith("public", StringComparison.Ordinal))
            .TakeWhile(line => !line.StartsWith("public static class Target", StringComparison.Ordinal))
            .Where(line => !(line.TrimStart().StartsWith("intrinsic private static", StringComparison.Ordinal) && line.EndsWith(';')))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal))
            .Select(line => Promises.Aggregate(line, (text, promise) => text.Replace(promise, "", StringComparison.Ordinal)))];
    }

    private static List<string> Errors(string statements)
    {
        var model = StandardModelProbe.Build(statements, out var binding, Types);
        var findings = new DiagnosticBag();
        ProgramAnalysisRunner.Run(model, findings);

        return [.. binding.Concat(findings.ToImmutableArray()).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Number.Value)];
    }
}
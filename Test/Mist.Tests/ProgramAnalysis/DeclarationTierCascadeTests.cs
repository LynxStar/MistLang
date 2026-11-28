using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// One mistake, one diagnostic, across the source to model to Stage 5 seam: one row per kind of declaration refusal is
/// parsed, built and run through every Stage 5 analyzer, and the declaration is the only place it is reported, however the
/// program goes on to use it. The queries that keep each use silent are proven where they live.
/// </summary>
[Trait("Tier", "4")]
public sealed class DeclarationTierCascadeTests : ProgramModelProbe
{
    public DeclarationTierCascadeTests()
        : base("MistDeclarationTierCascade_")
    {
    }

    protected override string Fixtures { get; } = """
        public owned class Engine
        {
            public int Rpm;
            public Engine(int rpm) { this.Rpm = rpm; }
            public void Rev() with borrowed { this.Rpm = this.Rpm + 1; }
        }

        public class Counter
        {
            public int Count;
            public void Bump() { this.Count = this.Count + 1; }
        }
        """;

    protected override string Preamble { get; } = "";

    [Theory]
    [InlineData("owned-base", "MIST0553", "public owned class Turbo : Counter { }", "owned var t = new Turbo(); t.Bump(); t.Bump();")]
    [InlineData("with-borrowed-on-ordinary", "MIST0554", "public class Dial { public int N; public void Set() with borrowed { this.N = 1; } }", "var d = new Dial(); d.Set(); d.Set();")]
    [InlineData("untiered-parameter-lent", "MIST0555",
        "public class Look { public static void Lend(borrowed Engine e) { } public static void Freeze(frozen Engine e) { } public static int Use(Engine e) { e.Rev(); Lend(e); Freeze(e); return e.Rpm; } }",
        "owned var e = new Engine(1); var n = Look.Use(e);")]
    [InlineData("lambda-parameter", "MIST0557", "public class Look { public static void Lend(borrowed Engine e) { } }",
        "var f = (Engine e) => { e.Rev(); Look.Lend(e); return 0; };")]
    [InlineData("untiered-result", "MIST0556", "public class Shop { public static Engine Make() { return new Engine(1); } public static void Lend(borrowed Engine e) { e.Rev(); } }",
        "owned var e = Shop.Make(); Shop.Lend(Shop.Make()); e.Rev();")]
    public void AMistakenDeclarationIsReportedOnceWhateverUsesIt(string mistake, string number, string types, string statements)
    {
        var findings = Analyse(statements, types);

        var diagnostic = Assert.Single(findings, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.True(diagnostic.Number.Value == number, $"{mistake}: expected {number}, got {diagnostic.Number.Value}: {diagnostic.Message}");
    }

    private List<Diagnostic> Analyse(string statements, string types)
    {
        var model = BuildModel(statements, types, extraPreamble: "", out var binding);
        var findings = new DiagnosticBag();

        ProgramAnalysisRunner.Run(model, findings);

        return [.. binding, .. findings.ToImmutableArray()];
    }
}
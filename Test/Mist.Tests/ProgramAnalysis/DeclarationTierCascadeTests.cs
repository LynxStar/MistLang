using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// One mistake, one diagnostic, across the source to model to Stage 5 seam: each row of the declaration decision is parsed,
/// built and run through every Stage 5 analyzer, and the declaration is the only place it is reported, however the program
/// goes on to use it.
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
    [InlineData("owned-ordinary-local", "MIST0554", "public class Keep { public static void Share(Counter k) { } public static void Swap(ref Counter k) { } }",
        "owned var c = new Counter(); Keep.Share(c); Keep.Swap(ref c); var d = c; c.Bump(); d.Bump();")]
    [InlineData("owned-ordinary-parameter", "MIST0554", "public class Keep { public static void Take(owned Counter k) { } }", "var c = new Counter(); Keep.Take(c); Keep.Take(c);")]
    [InlineData("frozen-ordinary-parameter", "MIST0554", "public class Keep { public Counter Held; public Keep() { this.Held = new Counter(); } public void Hold(frozen Counter k) { this.Held = k; } }",
        "var k = new Keep(); k.Hold(new Counter());")]
    [InlineData("with-borrowed-on-ordinary", "MIST0554", "public class Dial { public int N; public void Set() with borrowed { this.N = 1; } }", "var d = new Dial(); d.Set(); d.Set();")]
    [InlineData("untiered-parameter", "MIST0555", "public class Look { public static int Inspect(Engine e) { return e.Rpm; } }",
        "owned var e = new Engine(1); var a = Look.Inspect(e); var b = Look.Inspect(e); frozen Engine lease = e; var c = Look.Inspect(lease);")]
    [InlineData("untiered-parameter-lent", "MIST0555",
        "public class Look { public static void Lend(borrowed Engine e) { } public static void Freeze(frozen Engine e) { } public static int Use(Engine e) { e.Rev(); Lend(e); Freeze(e); return e.Rpm; } }",
        "owned var e = new Engine(1); var n = Look.Use(e);")]
    [InlineData("untiered-parameter-returned", "MIST0555", "public class Look { public static owned Engine Pass(Engine e) { return e; } }",
        "owned var e = new Engine(1); owned var f = Look.Pass(e);")]
    [InlineData("ref-frozen-parameter-lent", "MIST0555", "public class Look { public static void Lend(borrowed Engine e) { } public static void Peek(ref frozen Engine e) { e.Rev(); Lend(e); } }",
        "owned var e = new Engine(1); Look.Peek(ref e);")]
    [InlineData("lambda-parameter", "MIST0557", "public class Look { public static void Lend(borrowed Engine e) { } }",
        "var f = (Engine e) => { e.Rev(); Look.Lend(e); return 0; };")]
    [InlineData("indexer-parameter", "MIST0557", "public owned class Shop { int n; public int this[Engine k] { get { k.Rev(); return this.n; } } }",
        "owned var s = new Shop();")]
    [InlineData("lambda-result", "MIST0538", "", "var g = () => new Engine(2);")]
    [InlineData("operator-result-compound", "MIST0557",
        "public owned class Tok { public int V; public Tok(int v) { this.V = v; } public static Tok operator +(borrowed Tok a, borrowed Tok b) { return new Tok(a.V + b.V); } }",
        "owned var a = new Tok(1); owned var b = new Tok(2); a += b; owned var c = a + b; a = a + b;")]
    [InlineData("untiered-result", "MIST0556", "public class Shop { public static Engine Make() { return new Engine(1); } public static void Lend(borrowed Engine e) { e.Rev(); } }",
        "owned var e = Shop.Make(); Shop.Lend(Shop.Make()); e.Rev();")]
    [InlineData("owned-value-property", "MIST0557", "public owned class Garage { public Engine Main { get; set; } public Garage() { this.Main = new Engine(1); } }",
        "owned var g = new Garage(); owned var e = new Engine(2); g.Main = e; g.Main.Rev();")]
    [InlineData("lease-field", "MIST0558", "public owned class Car { borrowed Engine Main; public Car(owned Engine e) { this.Main = e; } }", "owned var c = new Car(new Engine(1));")]
    [InlineData("readonly-slot-borrow", "MIST0559", "public class Look { public static int Peek(readonly borrowed ref Engine e) { return e.Rpm; } }",
        "owned var e = new Engine(1); var r = Look.Peek(ref e); e.Rev();")]
    [InlineData("ref-owned", "MIST0560", "public class Look { public static void Steal(ref owned Engine e) { e = new Engine(2); } }",
        "owned var e = new Engine(1); Look.Steal(ref e); e.Rev();")]
    [InlineData("ref-frozen", "MIST0555", "public class Look { public static void Peek(ref frozen Engine e) { e = new Engine(9); } }",
        "owned var e = new Engine(1); Look.Peek(ref e); e.Rev();")]
    [InlineData("with-ref", "MIST0561", "public owned class Box { int N; public int Get() with ref { return this.N; } }", "owned var b = new Box(); var n = b.Get();")]
    [InlineData("moving-pattern-of-ordinary", "MIST0554", "", "var c = new Counter(); if(c is owned Counter mine) { mine.Bump(); }")]
    public void AMistakenDeclarationIsReportedOnceWhateverUsesIt(string mistake, string number, string types, string statements)
    {
        var findings = Analyse(statements, types);

        var diagnostic = Assert.Single(findings, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.True(diagnostic.Number.Value == number, $"{mistake}: expected {number}, got {diagnostic.Number.Value}: {diagnostic.Message}");
    }

    [Theory]
    [InlineData("owned Engine e;", OwnershipKind.Owned)]
    [InlineData("owned var o = new Engine(1); frozen Engine e = o;", OwnershipKind.Frozen)]
    [InlineData("owned Engine? h = new Engine(1); owned var e := h;", OwnershipKind.Owned)]
    public void EachLocalDeclarationRecordsTheTierItWroteAndWhereItWroteIt(string statements, OwnershipKind written)
    {
        var local = BodyIn(statements).Statements.OfType<LocalDeclarationStatement>().Last().Local;

        Assert.Equal(written, local.WrittenOwnership);
        Assert.Equal(written, local.Ownership);
        Assert.NotNull(local.DeclarationNode);
    }

    [Fact]
    public void APromotedResultLocalRecordsThatItWroteNoTier()
    {
        var model = BuildModel(
            "var r = Shop.Make();", "public class Shop { public static owned Standard.Result<Engine, int> Make() { return new Standard.Result<Engine, int>(); } }", "", out _,
            referenced: "namespace Standard; public class Result<T, E> { }");
        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");

        var local = run.Body!.Statements.OfType<LocalDeclarationStatement>().Single().Local;

        Assert.Equal(OwnershipKind.Owned, local.Ownership);
        Assert.Equal(OwnershipKind.Unrestricted, local.WrittenOwnership);
    }

    private List<Diagnostic> Analyse(string statements, string types)
    {
        var model = BuildModel(statements, types, extraPreamble: "", out var binding);
        var findings = new DiagnosticBag();

        ProgramAnalysisRunner.Run(model, findings);

        return [.. binding, .. findings.ToImmutableArray()];
    }
}
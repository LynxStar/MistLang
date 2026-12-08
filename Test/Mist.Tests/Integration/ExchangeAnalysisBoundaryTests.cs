using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

/// <summary>
/// The binding to analysis boundary for the exchange operators: a valid program that uses one reaches every Stage 5 rule
/// and comes out with no finding and no internal error.
/// </summary>
[Trait("Tier", "4")]
public sealed class ExchangeAnalysisBoundaryTests : ProgramModelProbe
{
    public ExchangeAnalysisBoundaryTests() : base("mist-exchange-analysis-seam-")
    {
    }

    protected override string Fixtures => "";

    protected override string Preamble => "";

    [Theory]
    [InlineData("swap", "int a = 1; int b = 2; a :=: b; var h = new Holder(); h.x :=: h.y; int[] items = [1, 2, 3]; items[0] :=: items[2]; Sink.Take(a);")]
    [InlineData("take", "int a = 1; int b = 0; b := a; var c := a; var h = new Holder(); Holder? n := h.next; for (var m := h.next; m is Holder; m = void) { } Sink.Take(b + c);")]
    [InlineData("replace", "int a = 1; int old = a =: 5; a =: 6; var h = new Holder(); var was = h.next =: new Holder(); Sink.Take(old);")]
    public void AValidExchangeReachesEveryRuleWithoutAFinding(string operatorName, string statements)
    {
        var source = $$"""
            namespace Probe;
            public class Sink { public static void Take(unknown value) { } }
            public class Holder
            {
                public int x;
                public int y;
                public Holder? next;
            }
            public class Probe
            {
                public static void Run() { {{statements}} }
            }
            """;
        var model = Build(source, out var binding);
        var bag = new DiagnosticBag();
        foreach(var finding in binding)
        {
            bag.Add(finding);
        }

        ProgramAnalysisRunner.Run(model, bag);
        var diagnostics = bag.ToImmutableArray().Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning).ToArray();
        Assert.True(diagnostics.Length == 0, $"{operatorName}: {string.Join(", ", diagnostics.Select(diagnostic => diagnostic.Number.Value))}");
    }
}
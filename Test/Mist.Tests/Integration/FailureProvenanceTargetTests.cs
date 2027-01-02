using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class FailureProvenanceTargetTests : ProgramModelProbe
{
    public FailureProvenanceTargetTests() : base("mist-failure-provenance-target-")
    {
    }

    protected override string Fixtures => """
        public class Box { public int Size; }
        public abstract IShape { int Area(); }
        """;

    protected override string Preamble => "";

    [Fact]
    public void BindingAndAnalysisReportEachMistakeOnceThroughTheSelectedTarget()
    {
        var model = Build($$"""
            namespace Probe;
            {{Fixtures}}
            public class Probe
            {
                static int Take(int n) { return n; }
                static void Reported() { var lost = Missing; var sum = lost + 1; Take(sum, 2); }
                static void Withheld(Box box) { var sum = box + 1; Take(sum, 2); }
                static void Replayed(IShape shape) { var area = shape.Area(); Take(area, 2); }
            }
            """, out var binding);
        Assert.Equal([("MIST0296", 7)], binding.Select(At));

        var bag = new DiagnosticBag();
        _ = ProgramAnalysisRunner.Run(model, bag);

        Assert.Equal(
            [("MIST0200", 8), ("MIST0385", 9)],
            bag.ToImmutableArray().Where(finding => finding.Severity == DiagnosticSeverity.Error).Select(At).OrderBy(finding => finding.Line));
        Assert.All(
            [BoundFailureView.Provenance.GetType(), typeof(OperationFailure), typeof(FailureRole), typeof(BoundOperation), typeof(OperationShape),
                typeof(IFailureValue), typeof(IFailureView)],
            type => Assert.Equal(Target(), type.Assembly.GetName().Name));
    }

    private static string? Target()
    {
        return typeof(FailureProvenanceTargetTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
    }

    private static (string Number, int Line) At(Diagnostic finding)
    {
        return (finding.Number.Value, finding.Position().Start.Line);
    }
}
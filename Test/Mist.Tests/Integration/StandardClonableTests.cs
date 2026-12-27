using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "3")]
public sealed class StandardClonableTests
{
    private const string Box = """
        public class Box : IClonable<Box>
        {
            public int Count;

            public Box() { this.Count = 0; }

            public Box Clone()
            {
                return new Box();
            }
        }
        """;

    private const string Twins = """
        public class Twins
        {
            public static T Twin<T>(T item) where T : IClonable<T>
            {
                return item.Clone();
            }
        }
        """;

    [Theory]
    [InlineData("var b = new Box(); IClonable<Box> x = b; var c = x.Clone();", false)]
    [InlineData("var b = new Box(); var c = Twins.Twin(b); var d = Twins.Twin(5);", true)]
    public void ACloneCalledThroughTheStandardSlotOnAnOrdinaryReceiver_IsAdmitted(string statements, bool throughABound)
    {
        var model = StandardModelProbe.Build(statements, out var binding, throughABound ? Box + Twins : Box);
        var findings = new DiagnosticBag();
        _ = ProgramAnalysisRunner.Run(model, findings);

        Assert.DoesNotContain(binding.Concat(findings.ToImmutableArray()), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }
}
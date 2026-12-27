// Tier 3 (Component): the REAL Standard/Experimental/List.mist carries the promises purity Requirement 9.3
// names -- a pure constructor, local readonly readers, local mutators -- so the spec's own example programs
// are built over the real Standard sources and judged by the rules. Each refusal is also a
// PurityRefusalTests row over a hand-built list; this class proves the declaration, not the rule.
// The samples in AllFeaturesV2 that use List<T> carry the runtime claim.

using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "3")]
public sealed class StandardListPurityTests
{
    private const string CallsImpure = "MIST0139";

    private const string Admitted = """
        public class Holder
        {
            public List<int> Items = new List<int>();
        }

        public class Listed
        {
            public static pure int Seeded()
            {
                var l = new List<int>();
                l.Add(1);
                return l.Count;
            }
        }
        """;

    private const string ReadsAnUnrestrictedList = """
        public class Listed
        {
            public static pure int Bad(List<int> xs)
            {
                return xs.Count;
            }
        }
        """;

    [Fact]
    public void APureScopeOwningAList_AndAConstructorlessTypeHoldingOne_IsAdmitted()
    {
        Assert.Empty(Errors(
            "var xs = new List<int>(); xs.Add(1); xs.Add(2); var seeded = Listed.Seeded(); var holder = new Holder(); holder.Items.Add(3); var held = holder.Items.Count;",
            Admitted));
    }

    [Fact]
    public void APureScopeReadingAnUnrestrictedListsCount_IsRefusedForWantingAReceiverItCreates()
    {
        var error = Assert.Single(Errors("var xs = new List<int>(); var read = Listed.Bad(xs);", ReadsAnUnrestrictedList));

        Assert.Equal(CallsImpure, error.Number.Value);
        Assert.Contains("Count", error.Message, StringComparison.Ordinal);
        Assert.Contains("local readonly", error.Message, StringComparison.Ordinal);
        Assert.Contains("a receiver the scope creates itself", error.Message, StringComparison.Ordinal);
    }

    private static List<Diagnostic> Errors(string statements, string types)
    {
        var model = StandardModelProbe.Build(statements, out var binding, types);
        var findings = new DiagnosticBag();
        _ = ProgramAnalysisRunner.Run(model, findings);

        return [.. binding.Concat(findings.ToImmutableArray()).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];
    }
}
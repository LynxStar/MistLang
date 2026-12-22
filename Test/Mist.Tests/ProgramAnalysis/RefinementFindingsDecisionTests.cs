using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class RefinementFindingsDecisionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData(true, 20L, 20L, "MIST0271", "Value '20' does not satisfy refinement '>= 21' on type 'DrinkingAge'.")]
    [InlineData(true, 18L, long.MaxValue, "MIST0273", "Cannot assign 'AdultAge' to 'DrinkingAge': '>= 18' does not imply '>= 21'.")]
    [InlineData(false, long.MinValue, long.MaxValue, "MIST0272", "Cannot assign 'int' to 'DrinkingAge' without proving its refinement '>= 21': narrow the value with a pattern first.")]
    [Trait("Tier", "2")]
    public void ARefusedAssignmentIsReportedByWhatIsKnownOfItsSource(bool refinedSource, long low, long high, string id, string message)
    {
        var target = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 21L, "DrinkingAge");
        var age = HandBuiltRefinements.Local(refinedSource ? h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "AdultAge") : h.Int, "age");

        var finding = Reported(context => RefinementFindings.Report(
            context, Admitted.Between(low, high), age, Requirement.OfType(target)!, DiagnosticSnapshot.Type(target), age, onConstraint: null));

        Assert.Equal((id, message), (finding.Number.Value, finding.Message));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefinedArgumentAgainstAWhereClauseIsReportedOnTheParameter()
    {
        var target = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 21L, name: null);
        var age = HandBuiltRefinements.Local(h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "AdultAge"), "age");

        var finding = Reported(context => RefinementFindings.Report(
            context, Admitted.AtLeast(18), age, Requirement.OfType(target)!, DiagnosticSnapshot.Type(target), age, onConstraint: "limit"));

        Assert.Equal(
            ("MIST0277", "Argument 'age' is not proven to satisfy the refinement constraint '>= 21' on parameter 'limit'."),
            (finding.Number.Value, finding.Message));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnIndexVariableOfOneKnownValueIsReportedAsThatValue()
    {
        var items = HandBuiltRefinements.Local(h.Sequence(), "items");
        var slot = HandBuiltRefinements.Local(h.Int, "slot");

        var finding = Reported(context => RefinementFindings.Report(
            context, Admitted.Exactly(5), slot, new Requirement(Admitted.Between(0, 2), []), new NameValue("items"), slot, onConstraint: null, onIndex: items));

        Assert.Equal(("MIST0274", "Index 5 is outside the bounds of 'items', which needs >= 0 and <= 2."), (finding.Number.Value, finding.Message));
    }

    [Theory]
    [InlineData(null, -2.5, "MIST0271", "Value '-2.5' does not satisfy refinement '> 0.5' on type 'AboveHalf'.")]
    [InlineData("ratio", -2.5, "MIST0276", "Value '-2.5' violates the refinement constraint '> 0.5' on parameter 'ratio'.")]
    [InlineData(null, null, "MIST0485", "Could not finish proving '> 0.5' for 'number' within the compiler's limit: add an explicit check on this path.")]
    [Trait("Tier", "2")]
    public void ARealValueIsViolatedOnlyWhenItsLiteralIsKnown(string? onConstraint, double? held, string id, string message)
    {
        var target = h.Refine(h.Double, ComparisonKind.GreaterThan, 0.5, onConstraint is null ? "AboveHalf" : null);
        var number = HandBuiltRefinements.Local(h.Double, "number");
        var literal = held is { } value ? LiteralValue.Of(h.Literal(value)) : null;

        var finding = Reported(context => RefinementFindings.ReportLiteral(
            context, number, target, DiagnosticSnapshot.Type(target), number, onConstraint, literal, LiteralPredicates.MatchLimit, held is null ? new Exhausted() : null));

        Assert.Equal((id, message), (finding.Number.Value, finding.Message));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnUnreadablePropertyPredicateIsStatedAsItsPattern()
    {
        var box = HandBuiltModel.Class("Box");
        var size = new Property("Size", h.Int, new MemberModifiers());
        var small = HandBuiltRefinements.RefinePattern(box, new PropertyPattern(HandBuiltModel.Node(), box,
            [new PropertySubpattern(HandBuiltModel.Node(), "Size", h.Compare(h.Int, ComparisonKind.LessThan, 3L), h.Int, new PropertyResult(size, box, []))]), "Small");
        var value = HandBuiltRefinements.Local(box, "box");

        var finding = Reported(context => RefinementFindings.ReportUnreadable(context, value, small, DiagnosticSnapshot.Type(small), value, onConstraint: null));

        Assert.Equal(
            ("MIST0272", "Cannot assign 'Box' to 'Small' without proving its refinement '{ Size: < 3 }': narrow the value with a pattern first."),
            (finding.Number.Value, finding.Message));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ANamedRefinementIsSpelledByItsNameAlone()
    {
        Assert.Equal("Positive", RefinementFindings.Snapshot(h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive")).Spelling);
    }

    private Diagnostic Reported(Action<AnalysisContext> report)
    {
        var diagnostics = new DiagnosticBag();
        report(h.Built.Context(new RefinementAnalyzer(), diagnostics));
        return Assert.Single(diagnostics.ToImmutableArray());
    }
}
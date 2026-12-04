using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CallBoundaryOwnershipTests
{
    [Theory]
    [InlineData("moved-on-one-branch-then-returned-owned")]
    [InlineData("moved-owned-parameter-then-moved-into-an-owned-binding")]
    [InlineData("moved-then-consumed-as-an-owned-receiver")]
    [InlineData("moved-then-moved-into-an-owned-binding")]
    [InlineData("moved-then-moved-into-an-owned-field")]
    [InlineData("moved-then-moved-into-an-owned-parameter")]
    [InlineData("moved-then-mutated")]
    [InlineData("moved-then-result-aliased-then-returned-owned")]
    [InlineData("moved-through-a-wrapper-then-returned-owned")]
    [InlineData("moved-to-a-constructor-then-returned-owned")]
    [InlineData("moved-to-a-local-function-then-returned-owned")]
    [InlineData("moved-to-a-static-method-then-returned-owned")]
    [InlineData("moved-to-an-instance-method-then-returned-owned")]
    [InlineData("moved-whole-then-copyable-field-read")]
    public void AMovedValueIsRefusedAtItsLaterUse(string fragment)
    {
        var findings = new CallBoundaryFragments().Analyze(fragment);
        var use = Assert.Single(findings);

        Assert.Equal(38, use.Position().Start.Column);

        Assert.Equal("hand-built.mist", use.Location.Path);
        Assert.Equal("MIST0227", use.Number.Value);
    }

    [Fact]
    public void ALoopMoveRefusesTheNextIterationsMoveAndTheReturn()
    {
        var findings = new CallBoundaryFragments().Analyze("moved-in-a-loop-then-returned-owned");

        Assert.Equal(
            [("MIST0227", 1), ("MIST0227", 38)],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)).OrderBy(finding => finding.Column));
        Assert.All(findings, finding => Assert.Equal("hand-built.mist", finding.Location.Path));
    }

    [Theory]
    [InlineData("lent-to-a-frozen-parameter-then-returned-owned")]
    [InlineData("lent-to-a-borrowed-parameter-then-returned-owned")]
    [InlineData("lent-to-a-readonly-ref-parameter-then-returned-owned")]
    [InlineData("moved-then-replaced-then-returned-owned")]
    [InlineData("moved-on-one-branch-and-replaced-there-then-returned-owned")]
    [InlineData("moved-in-a-loop-and-replaced-then-returned-owned")]
    [InlineData("copied-value-field-then-returned-owned")]
    public void AReturnedGrantOrAReplacementLeavesTheValueUsable(string fragment)
    {
        Assert.Empty(new CallBoundaryFragments().Analyze(fragment));
    }
}
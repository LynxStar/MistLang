using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.ReportFragments;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipReportThisTests
{
    private readonly ReportFragments r = new();

    [Fact]
    public void AUseOfThisItsWrittenLevelDoesNotAllowIsThisTierInsufficientNamingTheMemberAndTheLevelItWrites()
    {
        var self = new ThisExpression(HandBuiltModel.Node(9), r.Gauge);
        var refusal = new Refusal(Use(Under(BodyView.ThisRoot, r.Inner), UseAction.Borrow, self, Holder.Frozen, made: new Parameter("p", r.Gauge)), Holder: Holder.Frozen);
        var tune = new Method("Tune", r.Gauge, [], default) { DeclaringType = r.Gauge, DeclaredThisTier = ThisTier.Frozen };
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, self), new StepRefusals([refusal], []), r.View(), tune));

        Assert.Same(D.ThisTierInsufficient, found.Descriptor);
        Assert.Same(self.Node, found.At);
        Assert.Equal(["Tune", "frozen", "borrowed"], Args(found));
    }

    [Fact]
    public void AUseOfThisRefusedInAMemberThatWritesNoLevelIsThisTierInsufficientWithNoLevelToName()
    {
        var self = new ThisExpression(HandBuiltModel.Node(9), r.Gauge);
        var refusal = new Refusal(Use(BodyView.ThisPlace, UseAction.Borrow, self, Holder.Frozen, made: new Parameter("p", r.Gauge)), Holder: Holder.Frozen);
        var unwritten = new Method("Tune", r.Gauge, [], default) { DeclaringType = r.Gauge };

        Assert.Contains(nameof(D.ThisTierInsufficient), Assert.Throws<NotSupportedException>(() => Single(refusal, r.View())).Message, StringComparison.Ordinal);
        Assert.Contains(
            nameof(D.ThisTierInsufficient),
            Assert.Throws<NotSupportedException>(() => OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, self), new StepRefusals([refusal], []), r.View(), unwritten)).Message,
            StringComparison.Ordinal);
    }
}
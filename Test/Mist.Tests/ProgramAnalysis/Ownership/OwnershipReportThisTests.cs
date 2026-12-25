using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUseOfThisItsWrittenLevelDoesNotAllowIsThisTierInsufficientNamingTheMemberAndTheLevelItWrites(bool extension)
    {
        var receiver = new LocalVariable("c", r.Gauge) { IsReceiver = true };
        Expression self = extension ? Ref(receiver, 9) : new ThisExpression(HandBuiltModel.Node(9), r.Gauge);
        var place = Under(extension ? receiver : BodyView.ThisRoot, r.Inner);
        var refusal = new Refusal(Use(place, UseAction.Borrow, self, Holder.Frozen, made: new Parameter("p", r.Gauge)), Holder: Holder.Frozen);
        var tune = new Method("Tune", r.Gauge, [], default) { DeclaringType = r.Gauge, DeclaredThisTier = ThisTier.Frozen };
        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, self), new StepRefusals([refusal], []), r.View(), tune));

        Assert.Same(D.ThisTierInsufficient, found.Descriptor);
        Assert.Same(self.Node, found.At);
        Assert.Equal(["Tune", "frozen", "borrowed"], Args(found));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnwrittenReceiverAndALocalLentToAParameterBothReportIncompatibleLend(bool receiver)
    {
        var local = r.Local("source", Holder.ReadonlyRef);
        Expression source = receiver ? new ThisExpression(HandBuiltModel.Node(9), r.Gauge) : Ref(local, 9);
        var place = receiver ? BodyView.ThisPlace : new Place(local);
        var refusal = new Refusal(Use(place, UseAction.Borrow, source, Holder.ReadonlyRef, made: new Parameter("p", r.Gauge)), Holder: Holder.ReadonlyRef);
        var unwritten = new Method("Tune", r.Gauge, [], default) { DeclaringType = r.Gauge };

        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, source), new StepRefusals([refusal], []), r.View(), unwritten));

        Assert.Same(D.IncompatibleLend, found.Descriptor);
        Assert.Same(source.Node, found.At);
        Assert.Equal(["readonly ref", receiver ? "'this'" : "'source'", "borrowed", "p"], Args(found));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUseOfThisWithoutAWrittenLevelOrParameterNamesTheEffectiveTier(bool extension)
    {
        var receiver = new LocalVariable("c", r.Gauge) { IsReceiver = true };
        Expression self = extension ? Ref(receiver, 9) : new ThisExpression(HandBuiltModel.Node(9), r.Gauge);
        var place = extension ? new Place(receiver) : BodyView.ThisPlace;
        var refusal = new Refusal(Use(place, UseAction.Borrow, self, Holder.Frozen), Holder: Holder.Frozen);
        var unwritten = new Method("Tune", r.Gauge, [], default) { DeclaringType = r.Gauge };

        var found = Assert.Single(OwnershipReports.Of(new FlowStep(FlowStepKind.Evaluate, self), new StepRefusals([refusal], []), r.View(), unwritten));

        Assert.Equal("MIST0618", found.Descriptor.Number.Value);
        Assert.Equal(["borrow", extension ? "c" : "this", "'Tune'", "frozen", "borrowed"], Args(found));
    }
}
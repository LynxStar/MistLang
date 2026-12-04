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
public sealed class OwnershipReportMissingTests
{
    private readonly ReportFragments r = new();

    [Fact]
    public void ABorrowOfThisInAReadonlyGetterNamesItsEffectiveTierAndTheAction()
    {
        var getter = new Property("Count", r.Gauge, new MemberModifiers { IsReadonly = true }) { DeclaringType = r.Engine };
        var at = new ThisExpression(HandBuiltModel.Node(24), r.Engine);
        var parameter = new Parameter("value", r.Engine, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed));
        var use = Use(BodyView.ThisPlace, UseAction.Borrow, at, Holder.ReadonlyRef, made: parameter);
        var step = new FlowStep(FlowStepKind.Evaluate, at);
        var found = Assert.Single(OwnershipReports.Of(
            step, new StepRefusals([new Refusal(use, Holder: Holder.ReadonlyRef)], []), r.View(), getter));

        Assert.Same(D.EffectiveThisTierInsufficient, found.Descriptor);
        Assert.Equal("MIST0618", found.Descriptor.Number.Value);
        Assert.Equal(["borrow", "this", "'Count'", "readonly ref", "borrowed"], Args(found));
    }

    [Fact]
    public void ALeaseLocalDeclaredFromAFrozenSourceNamesTheLocal()
    {
        var source = r.Local("source", Holder.Frozen, type: r.Engine);
        var local = r.Local("target", Holder.Borrowed, type: r.Engine);
        var at = Ref(source, 25);
        var use = Use(new Place(source), UseAction.Borrow, at, Holder.Frozen, made: local) with { Until = local };
        var found = Single(new Refusal(use, Holder: Holder.Frozen), r.View());

        Assert.Equal("MIST0617", found.Descriptor.Number.Value);
        Assert.Equal(["frozen", "source", "borrowed", "target"], Args(found));
    }

    [Theory]
    [InlineData(false, "string interpolation")]
    [InlineData(true, "this list pattern")]
    public void AnImplicitDotNetOperationNamesTheOperationAndOperandType(bool listPattern, string operation)
    {
        var at = Ref(r.Local("item", type: r.Gauge), 26);
        var kind = listPattern ? ImplicitClrUse.ListPattern : ImplicitClrUse.Formatting;
        var found = Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, at, kind, r.Engine, ValueName: "item"), r.View());

        Assert.Equal("MIST0619", found.Descriptor.Number.Value);
        Assert.Equal([operation, "'item'", "Engine"], Args(found));
    }
}
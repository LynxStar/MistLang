using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.ReportFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class OwnershipReportMissingTests
{
    private readonly ReportFragments r = new();

    [Fact]
    public void ABorrowOfThisInAReadonlyGetterLacksAWrittenMethodTier()
    {
        var getter = new Property("Count", r.Gauge, new MemberModifiers { IsReadonly = true }) { DeclaringType = r.Engine };
        var at = new ThisExpression(HandBuiltModel.Node(24), r.Engine);
        var parameter = new Parameter("value", r.Engine, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed));
        var use = Use(BodyView.ThisPlace, UseAction.Borrow, at, Holder.ReadonlyRef, made: parameter);
        var step = new FlowStep(FlowStepKind.Evaluate, at);
        var exception = Assert.Throws<NotSupportedException>(() => OwnershipReports.Of(
            step, new StepRefusals([new Refusal(use, Holder: Holder.ReadonlyRef)], []), r.View(), getter));

        Assert.Contains("ThisTierInsufficient names a level the member writes", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALeaseLocalDeclaredFromAFrozenSourceHasNoTargetSlotToBeNamedIn()
    {
        var source = r.Local("source", Holder.Frozen, type: r.Engine);
        var local = r.Local("target", Holder.Borrowed, type: r.Engine);
        var at = Ref(source, 25);
        var use = Use(new Place(source), UseAction.Borrow, at, Holder.Frozen) with { Until = local };
        var exception = Assert.Throws<NotSupportedException>(() => Single(new Refusal(use, Holder: Holder.Frozen), r.View()));

        Assert.Contains("IncompatibleLend has no slot for the lease local the value is lent to", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("no finding of the ownership check carries", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedInterpolationOperandLacksANamedDotNetMember()
    {
        var at = Ref(r.Local("item", type: r.Engine), 26);
        var exception = Assert.Throws<NotSupportedException>(() => Single(new RowRefusal(RowReason.ClrMemberOnOwnedValue, at), r.View()));

        Assert.Contains("ClrMemberOnOwnedValue names the .NET member called", exception.Message, StringComparison.Ordinal);
    }
}
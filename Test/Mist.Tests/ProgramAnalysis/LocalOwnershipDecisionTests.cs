using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class LocalOwnershipDecisionTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData((int)Holder.Owner)]
    [InlineData((int)Holder.Borrowed)]
    [InlineData((int)Holder.Frozen)]
    [InlineData((int)Holder.ReadonlyRef)]
    public void AnUnwrittenNameCanOnlyFollowItsLendersGrant(int grant)
    {
        var source = (Holder)grant;
        var lender = new LocalVariable("lender", f.F.Engine);
        var local = new LocalVariable("local", f.F.Engine);
        var tiers = new BodyTiers(new CheckedBody(new object(), [], Holder.Owner));
        var view = new BodyView(new FlowGraphs(), name => ReferenceEquals(lender, name) ? source : tiers.Of(name), Holder.Owner, _ => null, Signatures.Empty, new CloneDerivation([f.F.Engine]));
        var use = new Use(new Place(lender), source, UseAction.Move, new object(), Until: local);
        Declare(tiers, local, use);

        _ = tiers.Settle(view);

        Assert.Equal(source, tiers.Of(local));
    }

    [Fact]
    public void AnUnwrittenNameOfAFreshValueRemainsAnOwner()
    {
        var local = new LocalVariable("local", f.F.Engine);
        var tiers = new BodyTiers(new CheckedBody(new object(), [], Holder.Owner));
        var view = new BodyView(new FlowGraphs(), tiers.Of, Holder.Owner, _ => null, Signatures.Empty, new CloneDerivation([f.F.Engine]));
        var use = new Use(new Place(new object()), Holder.Owner, UseAction.Move, new object(), Until: local);
        Declare(tiers, local, use);

        _ = tiers.Settle(view);

        Assert.Equal(Holder.Owner, tiers.Of(local));
    }

    [Theory]
    [InlineData(false, (int)Holder.Frozen)]
    [InlineData(true, (int)Holder.ReadonlyRef)]
    public void AUseOfTheLenderLowersTheInferredLocalUntilTheUseIsAllowed(bool writes, int expected)
    {
        var lender = new LocalVariable("lender", f.F.Engine);
        var local = new LocalVariable("local", f.F.Engine);
        var tiers = new BodyTiers(new CheckedBody(new object(), [], Holder.Owner));
        var view = new BodyView(new FlowGraphs(), tiers.Of, Holder.Owner, _ => null, Signatures.Empty, new CloneDerivation([f.F.Engine]));
        var source = new Place(lender);
        var declaredAt = new object();
        Declare(tiers, local, new Use(source, Holder.Owner, UseAction.Move, declaredAt, Until: local));
        var later = new Use(source, Holder.Owner, writes ? UseAction.Write : UseAction.Read, new object());

        Assert.True(tiers.Charge([new Refusal(later, Moved: source, MovedAt: declaredAt)], view));
        Assert.Equal(Holder.Borrowed, tiers.Of(local));
        Assert.True(tiers.Charge([new Refusal(later, Lent: new Grant(source, Holder.Borrowed, local, declaredAt))], view));
        if(writes)
        {
            Assert.True(tiers.Charge([new Refusal(later, Lent: new Grant(source, Holder.Frozen, local, declaredAt))], view));
        }

        Assert.Equal((Holder)expected, tiers.Of(local));
    }

    [Fact]
    public void ARequiredMoveThroughAnInferredViewRemainsARefusalWhenNoTierWorks()
    {
        var lender = new LocalVariable("lender", f.F.Engine);
        var local = new LocalVariable("local", f.F.Engine);
        var tiers = new BodyTiers(new CheckedBody(new object(), [], Holder.Owner));
        var view = new BodyView(new FlowGraphs(), name => ReferenceEquals(lender, name) ? Holder.ReadonlyRef : tiers.Of(name), Holder.Owner, _ => null, Signatures.Empty, new CloneDerivation([f.F.Engine]));
        Declare(tiers, local, new Use(new Place(lender), Holder.ReadonlyRef, UseAction.LiveView, new object(), Until: local));
        _ = tiers.Settle(view);
        var refusal = new Refusal(new Use(new Place(local), Holder.ReadonlyRef, UseAction.Move, new object()), Holder.ReadonlyRef);

        Assert.False(tiers.Charge([refusal], view));
        Assert.Equal((local, refusal), Assert.Single(tiers.Untiered));
    }

    private static void Declare(BodyTiers tiers, LocalVariable local, Use source)
    {
        tiers.Record([new(new FlowStep(FlowStepKind.Declare, new object()), [new Call { Starts = [new Place(local)], Uses = [source] }])]);
    }
}
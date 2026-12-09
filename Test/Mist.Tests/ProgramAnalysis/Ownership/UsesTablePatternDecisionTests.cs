using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTablePatternDecisionTests
{
    private readonly PatternFragments p = new();
    private readonly UsesFragments u;

    public UsesTablePatternDecisionTests()
    {
        u = p.U;
    }

    [Fact]
    public void AnOwnedElementBoundAfterTheFirstTuplePositionIsRefusedAtThatPosition()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Int32, u.F.Engine);
        var e = u.Local("e", u.F.Engine, Holder.Frozen);
        var named = Any(u.F.Engine, e);
        var tuple = Tuple(pair, null, false, Any(u.F.Int32, u.Local("k", u.F.Int32)), named);

        var bind = Assert.Single(u.At(named, p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple), FlowStepKind.Bind));

        Assert.Equal([RowReason.MemberBoundByPattern], bind.Refused.Select(refusal => refusal.Reason));
        Assert.Equal(new TupleElement(tuple, 1), bind.Refused[0].Subject);
        Assert.Empty(bind.Uses);
        Assert.Equal(new Place(e), Assert.Single(bind.Starts));
    }

    [Fact]
    public void ACopyableElementBoundAfterAnOwnedOneIsNeitherRefusedNorAGrant()
    {
        var pair = OwnedSlotFragments.Tuple(u.F.Engine, u.F.Int32);
        var named = Any(u.F.Int32, u.Local("k", u.F.Int32));
        var tuple = Tuple(pair, null, false, Any(u.F.Engine), named);

        var bind = Assert.Single(u.At(named, p.Is(UsesFragments.Ref(u.Local("t", pair)), tuple), FlowStepKind.Bind));

        Assert.Empty(bind.Uses);
        Assert.Empty(bind.Refused);
    }
}
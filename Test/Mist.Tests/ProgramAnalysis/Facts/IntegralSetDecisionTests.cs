using Mist.ProgramAnalysis.Facts;

namespace Mist.Tests.ProgramAnalysis.Facts;

// The intersection endpoints and the merging of finite ranges are pinned through Bag and the refinement flows.
[Trait("Tier", "1")]
public sealed class IntegralSetDecisionTests
{
    [Fact]
    public void ARangeUnboundedBelowSortsFirstWhicheverSideOfTheUnionItComesFrom()
    {
        var above = new IntegralSet([new(5, 10)]);
        var below = new IntegralSet([new(null, 0)]);

        var union = above.Or(below);

        Assert.True(union.Contains(-3));
        Assert.False(union.Contains(3));
        Assert.Equal(below.Or(above), union);
    }
}
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class UsesTableCoverageTests
{
    [Fact]
    public void EveryModelNodeKindAndEveryStepCarrierHasExactlyOneRow()
    {
        var kinds = BodyWalker.Kinds.Append(typeof(TupleElement)).Select(kind => kind.Name).Order();
        var rows = UsesTable.All.Select(row => row.Kind.Name).Order();

        Assert.Equal(kinds, rows);
    }
}
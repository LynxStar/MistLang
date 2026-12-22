using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class CloneSlotLevelTests
{
    [Theory]
    [InlineData(ThisTier.None, null, false)]
    [InlineData(ThisTier.ReadonlyRef, null, false)]
    [InlineData(ThisTier.Frozen, ThisTier.Frozen, true)]
    [InlineData(ThisTier.Frozen, null, true)]
    [InlineData(ThisTier.Borrowed, null, true)]
    [InlineData(ThisTier.Owned, ThisTier.Owned, true)]
    public void TheCloneSlotComparesPublishedReceiverLevels(ThisTier fillerLevel, ThisTier? written, bool refused)
    {
        var f = new CloneFragments();
        var box = Class("Box", owned: true);
        var clone = Method(box, "Clone", box, null);
        clone.DeclaredThisTier = written;
        var signatures = new Signatures(new Dictionary<object, MemberSignature>
        {
            [f.Slot] = MemberSignature.Nothing with { Level = ThisTier.ReadonlyRef },
            [clone] = MemberSignature.Nothing with { Level = fillerLevel },
        }, new Dictionary<object, MemberSignature>(), new Dictionary<object, MemberSignature>());

        var finding = OwnershipReports.CloneSlotLevel(box, f.Slot, clone, signatures, HandBuiltModel.Node());

        if(refused)
        {
            Assert.Equal(ProgramAnalysisDiagnostics.CloneSlotReceiverLevel, Assert.IsType<Finding>(finding).Descriptor);
        }
        else
        {
            Assert.Null(finding);
        }
    }
}
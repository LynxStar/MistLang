using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class SlotLevelDecisionTests
{
    [Theory]
    [InlineData(ThisTier.Borrowed, ThisTier.Owned, true)]
    [InlineData(ThisTier.ReadonlyRef, ThisTier.Borrowed, true)]
    [InlineData(ThisTier.ReadonlyRef, ThisTier.Frozen, true)]
    [InlineData(ThisTier.Borrowed, ThisTier.Borrowed, false)]
    [InlineData(ThisTier.Borrowed, ThisTier.Frozen, false)]
    [InlineData(ThisTier.ReadonlyRef, ThisTier.ReadonlyRef, false)]
    [InlineData(ThisTier.Borrowed, ThisTier.None, false)]
    [InlineData(ThisTier.None, ThisTier.Owned, false)]
    public void AFillerIsRefusedOnlyWhereItNeedsAHigherLevelThanASlotThatStatesOne(ThisTier slot, ThisTier filler, bool refused)
    {
        var finding = OwnershipReports.SlotLevel(
            HandBuiltModel.OwnedClass("Page"), new AbstractType("IPoke", "Probe", new Scope(null), null, null), ("Poke", "Stab"), slot, filler, HandBuiltModel.Node());

        if(refused)
        {
            Assert.Equal(ProgramAnalysisDiagnostics.SlotReceiverLevel, Assert.IsType<Finding>(finding).Descriptor);
        }
        else
        {
            Assert.Null(finding);
        }
    }

    [Fact]
    public void TheReportNamesTheSlotTheFillerAndBothLevels()
    {
        var finding = Assert.IsType<Finding>(OwnershipReports.SlotLevel(
            HandBuiltModel.OwnedClass("Page"), new AbstractType("IPoke", "Probe", new Scope(null), null, null), ("Poke", "Stab"), ThisTier.Borrowed, ThisTier.Owned, HandBuiltModel.Node()));

        Assert.Equal(
            ["Page", "Poke", "IPoke", "Stab", "owned", "borrowed"],
            finding.Args.Select(arg => arg switch { NameValue name => name.Name, EnumValue level => level.Token, TypeValue type => type.Spelling, _ => arg.ToString() }));
    }
}
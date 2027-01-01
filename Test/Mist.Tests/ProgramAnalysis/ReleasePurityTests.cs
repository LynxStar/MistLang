using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReleasePurityTests
{
    private const string CallsImpure = "MIST0139";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void APureMemberCallLeavesTheImpureExitDropToBeJudged()
    {
        Refused(fragments.PureMethodCallsAPureMemberOnALinearLocal(), CallsImpure, "drop 'h'");
    }

    [Fact]
    public void DropOfReturnedResourceIsJudged()
    {
        Refused(fragments.PureMethodHoldsALinearWhoseDropHandsBackAnImpureLinear(), CallsImpure, "drop 'b'");
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted)]
    [InlineData(OwnershipKind.Owned)]
    public void DeclaredDropIsJudgedForFieldsItStillOwns(OwnershipKind ownership)
    {
        Refused(fragments.DeclaredPureDropOwesAnImpureFieldDrop(ownership), CallsImpure, "drop 'H'");
    }

    [Fact]
    public void ALinearContainersSynthesizedDropOfATypeParameterFieldIsJudged()
    {
        Refused(fragments.PureMethodDropsAGenericContainerOfAnImpureLinear(), CallsImpure, "drop 'g'");
    }
}
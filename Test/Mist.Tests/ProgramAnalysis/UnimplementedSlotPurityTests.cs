using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class UnimplementedSlotPurityTests
{
    private const string CallsImpure = "MIST0139";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void ClrInterfaceSlotWithNoMistImplementerIsRefused()
    {
        Refused(fragments.ClrInterfaceSlotWithNoMistImplementer(), CallsImpure, "'Add'");
    }
}
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyFormattingTests
{
    private const string ReadonlyCallsMutable = "MIST0257";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void ReadonlyMemberInterpolatesAMistIFormattableThatWrites()
    {
        Refused(fragments.ReadonlyMemberInterpolatingAMistIFormattable(), ReadonlyCallsMutable, "'ToString'");
    }
}
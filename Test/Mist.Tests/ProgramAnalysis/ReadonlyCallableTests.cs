using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.PurityAssertions;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyCallableTests
{
    private const string ReadonlyCallsMutable = "MIST0257";

    private readonly PurityFragments fragments = new();

    [Fact]
    public void DeclaredReadonlyMemberInvokesANonPureFunctionValue()
    {
        Refused(fragments.ReadonlyMemberCallingAFunctionValue(pure: false), ReadonlyCallsMutable, "'f'");
    }

    [Fact]
    public void DeclaredReadonlyMemberInvokingAPureFunctionValue_IsAdmitted()
    {
        Assert.Empty(fragments.ReadonlyMemberCallingAFunctionValue(pure: true));
    }
}
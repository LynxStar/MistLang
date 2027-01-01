using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PureCallableRuntimeTests
{
    private const string Untestable = "MIST0146";

    private readonly PuritySoundnessFragments soundness = new();

    [Fact]
    public void AGenericTypeTest_InstantiatedWithAPureFunctionType_IsUntestable()
    {
        var finding = Assert.Single(soundness.GenericClosing(asExpression: true, soundness.Function(pure: true, soundness.Integer)));

        Assert.Equal(Untestable, finding.Number.Value);
        Assert.Contains("pure func<", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GenericTypeTestInstantiatedWithInt()
    {
        Assert.Empty(soundness.GenericClosing(asExpression: false, soundness.Integer));
    }

    [Fact]
    public void GenericAsInstantiatedWithString()
    {
        Assert.Empty(soundness.GenericClosing(asExpression: true, soundness.Text));
    }
}
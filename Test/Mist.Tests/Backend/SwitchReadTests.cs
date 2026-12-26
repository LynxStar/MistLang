using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SwitchReadTests
{
    [Theory]
    [InlineData(true, "(seen || ((cell = source.Next) is var _ && (seen = true)))")]
    [InlineData(false, "(seen ? cell : (seen = true) ? cell = source.Next : cell)")]
    public void OnlyTheUnseenBranchEvaluatesTheGetter(bool inPlace, string expected)
    {
        Assert.Equal(expected, BodyEmitter.ReadOnce("seen", "cell", "source.Next", inPlace));
    }
}
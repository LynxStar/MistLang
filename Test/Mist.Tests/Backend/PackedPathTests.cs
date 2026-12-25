using Mist.Backends.CSharpTranspiler.Emitter;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PackedPathTests
{
    [Fact]
    public void MetadataBackingNamesBecomeDistinctValidAccessorNames()
    {
        var backing = PackedEmitter.PathName(["Range", "<Start>k__BackingField"]);
        var ordinary = PackedEmitter.PathName(["Range", "Start"]);

        Assert.DoesNotContain('<', backing);
        Assert.DoesNotContain('>', backing);
        Assert.NotEqual(ordinary, backing);
    }
}
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "1")]
public sealed class DefaultInstanceTests
{
    [Fact]
    public void AClassDefaultThatBypassesTheUserConstructorSelectsEmptyStorage()
    {
        var type = HandBuiltModel.Class("Options");

        var instance = BodyLowering.DefaultInstance("default", type, bypassConstructor: true);

        var construction = Assert.IsType<Construct>(instance);
        Assert.Same(type, construction.Type);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<string>>(construction.StorageFields));
        Assert.Empty(construction.Arguments);
        Assert.Null(construction.Target);
    }
}
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "1")]
public sealed class StorageConstructorTests
{
    [Fact]
    public void StorageArgumentsStayOrderedAfterTheTagsThatSeparateDeclaredConstructors()
    {
        var owner = new CsNamed("Demo", "Record");
        var count = new CsNamed("System", "Int32");
        var text = new CsNamed("System", "String");

        var shape = StorageConstructor.Create(owner, ["count", "title"], [count, text], [2, 3, 4, 6]);

        Assert.Equal(3, shape.Tags);
        Assert.Equal([count, text], shape.Signature.Parameters.Skip(shape.Tags));
    }
}
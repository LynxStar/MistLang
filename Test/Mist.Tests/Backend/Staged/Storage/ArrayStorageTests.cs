using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Storage;

[Trait("Tier", "1")]
public sealed class ArrayStorageTests
{
    [Theory]
    [InlineData("Span<,>")]
    [InlineData("ReadOnlySpan<,>")]
    public void AViewOfAStructCannotBeKeptAcrossAWait(string name)
    {
        var model = new HandBuiltModel();
        var length = new UnknownValueType(model.Type("Int32"));
        var view = new ConstructedType(model.Type(name), [HandBuiltModel.Struct("Cell"), length]);

        Assert.Equal(Held.OnStackOnly, Representation.Holds(view));
    }
}
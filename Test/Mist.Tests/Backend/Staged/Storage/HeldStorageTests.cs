using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Storage;

[Trait("Tier", "1")]
public sealed class HeldStorageTests
{
    private readonly StructType tally = HandBuiltModel.Struct("Tally");

    private readonly ClassType box = HandBuiltModel.Class("Box");

    [Fact]
    public void AStructIsHeldByValueAndAClassByReference()
    {
        Assert.Equal(Held.ByValue, Representation.Holds(tally));
        Assert.Equal(Held.ByValue, Representation.Holds(new TupleType([tally, box])));
        Assert.Equal(Held.ByReference, Representation.Holds(box));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HowANewtypeOrAnEnumIsHeldIsRefusedInsteadOfAnsweredAsAReference(bool newtype)
    {
        IMistType type = newtype ? HandBuiltModel.Newtype("Score", tally) : HandBuiltModel.Enum("Colour", HandBuiltModel.Class("Int32"));

        var refusal = Assert.Throws<UnsupportedConstructException>(() => Representation.Holds(type));

        Assert.Equal($"how a value of {type.Name} is held", refusal.Message);
    }
}
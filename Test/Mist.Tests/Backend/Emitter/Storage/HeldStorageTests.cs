using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Storage;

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

    [Fact]
    public void AnIntegralEnumIsHeldByValue()
    {
        var type = HandBuiltModel.Enum("Colour", new StructType("Int32", "Standard", null, null, null));

        Assert.Equal(Held.ByValue, Representation.Holds(type));
    }

    [Fact]
    public void HowANewtypeIsHeldIsRefusedInsteadOfAnsweredAsAReference()
    {
        var type = HandBuiltModel.Newtype("Score", tally);

        var refusal = Assert.Throws<UnsupportedConstructException>(() => Representation.Holds(type));

        Assert.Equal($"how a value of {type.Name} is held", refusal.Message);
    }
}
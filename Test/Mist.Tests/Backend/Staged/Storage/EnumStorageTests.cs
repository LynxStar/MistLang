using System.Numerics;
using Mist.Backends.CSharpTranspiler.Staged.Storage;
using Mist.ProgramAnalysis.Content;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Staged.Storage;

[Trait("Tier", "1")]
public sealed class EnumStorageTests
{
    [Fact]
    public void AClassPayloadDoesNotMakeItsEnumAReference()
    {
        var type = HandBuiltModel.Enum("Corner", HandBuiltModel.Class("Point"));
        var stored = new CsNamed("Example", "Corner");

        Assert.Equal(Held.ByValue, Representation.Holds(type));
        Assert.True(OptionalStorage.Choose(type, stored).Type is CsConstructed { Definition.Name: "Nullable", Arguments: [var inner] }
            && inner == stored);
    }

    [Fact]
    public void SparseFlagsKeepTheDeclaredSizeAndTheOffsetsOfTheOccupiedBytes()
    {
        var flags = new FlagValues((BigInteger.One << 1050) | 1, 8096 * 8, "0", []);

        var layout = FlagLayout.Choose(flags);

        Assert.Equal(8096, layout.Size);
        Assert.Equal<int>([0, 131], layout.Offsets);
        Assert.Equal(4, FlagLayout.Byte(flags.Mask, 131));
    }
}
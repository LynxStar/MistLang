using Mist.Backends.CSharpTranspiler.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedReflectionTests
{
    [Fact]
    public void AnImportedPrivateNestedValueRoundTripsWithoutChangingItsNeighbours()
    {
        var bytes = Enumerable.Repeat((byte)0xA5, 8).ToArray();
        var number = new PackedReflection.Shape("integer", 32, true, "0", [], [], []);
        var child = new PackedReflection.Shape("struct", 32, false, "0", [new("<X>k__BackingField", 0, number)], [], []);
        var shape = child with { Parts = [new("part", 0, child)] };

        PackedReflection.Write(ref bytes[0], bytes.Length, 1, shape, new Hidden(42));
        var copy = PackedReflection.Read<Hidden>(in bytes[0], bytes.Length, 1, shape);

        Assert.Equal(42, copy.X);
        Assert.Equal(1, bytes[0] & 1);
        Assert.Equal(0xA4, bytes[4] & 0xFE);
        Assert.Equal(0xA5, bytes[5]);
        Assert.True(PackedReflection.Equal(copy, new Hidden(42), shape));
        Assert.Equal(PackedReflection.Hash(copy, shape), PackedReflection.Hash(new Hidden(42), shape));
    }

    private readonly struct Hidden(int x)
    {
        private readonly Part part = new(x);
        public int X => part.X;

        private readonly struct Part(int value)
        {
            public int X { get; } = value;
        }
    }
}
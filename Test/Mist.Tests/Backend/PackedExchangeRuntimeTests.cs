using Mist.Backends.CSharpTranspiler.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedExchangeRuntimeTests
{
    [Fact]
    public void ASwapWithinOneByteReadsBothValuesAndPreservesNeighbours()
    {
        var value = new Bits { A = 7, B = 2, Guard = true };

        MistPacked.Swap<Bits, Bits, int>(ref value, new MistPacked.Slot([nameof(Bits.A)]), ref value, new MistPacked.Slot([nameof(Bits.B)]));

        Assert.Equal(2, value.A);
        Assert.Equal(7, value.B);
        Assert.True(value.Guard);
    }

    [Fact]
    public void AMixedSwapWritesBothKindsOfLocation()
    {
        var value = new Bits { A = 7, B = 2, Guard = true };
        var other = 4;

        MistPacked.Swap<Bits, int, int>(ref value, new MistPacked.Slot([nameof(Bits.A)]), ref other, null);
        Assert.Equal(4, value.A);
        Assert.Equal(7, other);
        MistPacked.Swap<int, Bits, int>(ref other, null, ref value, new MistPacked.Slot([nameof(Bits.B)]));

        Assert.Equal(4, value.A);
        Assert.Equal(7, value.B);
        Assert.Equal(2, other);
        Assert.True(value.Guard);
    }

    [Fact]
    public void AReplaceYieldsTheOldComponentAndStoresOnlyItsReplacement()
    {
        var value = new Bits { A = 7, B = 2, Guard = true };

        var old = MistPacked.Replace(0, ref value, new MistPacked.Slot([nameof(Bits.A)]));

        Assert.Equal(7, old);
        Assert.Equal(0, value.A);
        Assert.Equal(2, value.B);
        Assert.True(value.Guard);
    }

    [Fact]
    public void ARegionSlotReachesAComponentBelowItAndPreservesNeighbours()
    {
        byte[] region = [0b1_010_111_1, 0xFF];
        var small = new MistPacked.Shape("integer", 3, false, "0", [], [], []);
        var pair = new MistPacked.Shape("struct", 6, false, "0", [new("A", 0, small), new("B", 3, small)], [], []);
        var slot = new MistPacked.Slot([], pair, 1, region.Length);

        MistPacked.Swap<byte, byte, int>(ref region[0], slot.Within(["A"]), ref region[0], slot.Within(["B"]));
        var old = MistPacked.Replace(5, ref region[0], slot.Within(["B"]));

        Assert.Equal(7, old);
        Assert.Equal([0b1_101_010_1, 0xFF], region);
    }

    private struct Bits
    {
        private byte stored;

        public int A
        {
            readonly get => stored & 7;
            set => stored = (byte)((stored & ~7) | value);
        }

        public int B
        {
            readonly get => (stored >> 3) & 7;
            set => stored = (byte)((stored & ~(7 << 3)) | (value << 3));
        }

        public bool Guard
        {
            readonly get => (stored & 128) != 0;
            set => stored = (byte)((stored & 127) | (value ? 128 : 0));
        }
    }
}
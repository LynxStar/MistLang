using Mist.Backends.CSharpTranspiler.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedExchangeRuntimeTests
{
    [Fact]
    public void ASwapWithinOneByteReadsBothValuesAndPreservesNeighbours()
    {
        var value = new Bits { A = 7, B = 2, Guard = true };

        PackedAccess.Swap(ref value, ASlot, ref value, BSlot);

        Assert.Equal(2, value.A);
        Assert.Equal(7, value.B);
        Assert.True(value.Guard);
    }

    [Fact]
    public void AMixedSwapWritesBothKindsOfLocation()
    {
        var value = new Bits { A = 7, B = 2, Guard = true };
        var other = 4;

        PackedAccess.Swap(ref value, ASlot, ref other, null);
        Assert.Equal(4, value.A);
        Assert.Equal(7, other);
        PackedAccess.Swap(ref other, null, ref value, BSlot);

        Assert.Equal(4, value.A);
        Assert.Equal(7, value.B);
        Assert.Equal(2, other);
        Assert.True(value.Guard);
    }

    [Fact]
    public void AReplaceYieldsTheOldComponentAndStoresOnlyItsReplacement()
    {
        var value = new Bits { A = 7, B = 2, Guard = true };

        var old = PackedAccess.Replace(0, ref value, ASlot);

        Assert.Equal(7, old);
        Assert.Equal(0, value.A);
        Assert.Equal(2, value.B);
        Assert.True(value.Guard);
    }

    [Fact]
    public void ARegionSlotReachesAComponentBelowItAndPreservesNeighbours()
    {
        byte[] region = [0b1_010_111_1, 0xFF];
        var left = ByteSlot(1);
        var right = ByteSlot(4);

        PackedAccess.Swap(ref region[0], left, ref region[0], right);
        var old = PackedAccess.Replace(5, ref region[0], right);

        Assert.Equal(7, old);
        Assert.Equal([0b1_101_010_1, 0xFF], region);
    }

    private static readonly PackedAccess.Slot<Bits, int> ASlot = new(static (ref Bits value) => value.A, static (ref Bits value, int part) => value.A = part);
    private static readonly PackedAccess.Slot<Bits, int> BSlot = new(static (ref Bits value) => value.B, static (ref Bits value, int part) => value.B = part);

    private static PackedAccess.Slot<byte, int> ByteSlot(int offset)
    {
        return new PackedAccess.Slot<byte, int>((ref byte first) => (int)PackedBits.Read(in first, offset, 3),
            (ref byte first, int value) => PackedBits.Write(ref first, offset, 3, (ulong)value));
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
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Mist.ProgramAnalysis.Packed;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "1")]
public sealed class PackedSlotTests
{
    private static readonly ulong[] Storages = [0UL, ulong.MaxValue, 0xAAAAAAAAAAAAAAAAUL, 0x5555555555555555UL, 0x0123456789ABCDEFUL];

    [Fact]
    public void WritingAFieldAtItsLowestHighestAndBoundaryValuesKeepsEveryOtherBitAtEveryWidthAndOffset()
    {
        var checkedSlots = 0;
        for(var width = 1; width <= 64; width++)
        {
            for(var offset = 0; offset + width <= 64; offset++)
            {
                foreach(var signed in new[] { false, true })
                {
                    var plain = new PackedSlot(offset, width, signed);
                    foreach(var defaults in new[] { 0UL, 1UL, plain.Mask, 0x0123456789ABCDEFUL & plain.Mask })
                    {
                        var slot = plain with { DefaultBits = defaults };
                        foreach(var bits in new[] { 0UL, 1UL, slot.Mask, slot.Mask >> 1, (slot.Mask >> 1) + 1, slot.Mask - 1 })
                        {
                            foreach(var storage in Storages)
                            {
                                var written = slot.Write(storage, bits);

                                Assert.Equal(bits & slot.Mask, slot.Read(written));
                                Assert.Equal(0UL, (written ^ storage) & ~slot.Placed);
                            }
                        }

                        checkedSlots++;
                    }
                }
            }
        }

        Assert.Equal(2080 * 2 * 4, checkedSlots);
    }

    [Property(MaxTest = 500)]
    public Property AWriteIsReadBackAndTouchesNoNeighbour(PositiveInt widthSeed, NonNegativeInt offsetSeed, bool negative, ulong defaults, ulong storage, ulong bits, ulong other)
    {
        var width = (widthSeed.Get - 1) % 64 + 1;
        var offset = offsetSeed.Get % (65 - width);
        var slot = new PackedSlot(offset, width, negative);
        slot = slot with { DefaultBits = defaults & slot.Mask };

        var once = slot.Write(storage, bits);
        var twice = slot.Write(once, other);

        return (slot.Read(once) == (bits & slot.Mask)
            && slot.Read(twice) == (other & slot.Mask)
            && ((once ^ storage) & ~slot.Placed) == 0
            && ((twice ^ storage) & ~slot.Placed) == 0
            && slot.Write(twice, bits) == once).ToProperty();
    }

    [Fact]
    public void ClearStorageReadsAsTheDefaultOfEveryWidth()
    {
        for(var width = 1; width <= 64; width++)
        {
            var slot = new PackedSlot(64 - width, width);
            slot = slot with { DefaultBits = slot.Mask - (slot.Mask >> 1) };

            Assert.Equal(slot.DefaultBits, slot.Read(0));
            Assert.Equal(0UL, slot.Write(ulong.MaxValue, slot.DefaultBits) & slot.Placed);
        }
    }

    [Fact]
    public void ASignedFieldHoldsItsLowestItsHighestAndMinusOneAtEveryWidth()
    {
        for(var width = 1; width <= 64; width++)
        {
            var signed = new PackedSlot(0, width, Signed: true);
            var unsigned = new PackedSlot(0, width);

            Assert.Equal(-((Int128)1 << (width - 1)), signed.Lowest);
            Assert.Equal(((Int128)1 << (width - 1)) - 1, signed.Highest);
            Assert.Equal(((Int128)1 << width) - 1, unsigned.Highest);
            Assert.Equal((Int128)0, unsigned.Lowest);
            foreach(var value in new[] { signed.Lowest, signed.Highest, -1, 0 })
            {
                Assert.Equal(value, signed.Value(signed.Bits(value)));
            }

            foreach(var value in new[] { unsigned.Lowest, unsigned.Highest, unsigned.Highest >> 1, (unsigned.Highest >> 1) + 1 })
            {
                Assert.Equal(value, unsigned.Value(unsigned.Bits(value)));
            }
        }
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(0, 1, 1)]
    [InlineData(0, 2, 2)]
    [InlineData(0, 7, 3)]
    [InlineData(0, 8, 4)]
    [InlineData(0, 255, 8)]
    [InlineData(0, 256, 9)]
    [InlineData(3, 9, 4)]
    [InlineData(-1, 0, 1)]
    [InlineData(-1, 1, 2)]
    [InlineData(-4, 3, 3)]
    [InlineData(-5, 3, 4)]
    [InlineData(-4, 4, 4)]
    [InlineData(-128, 127, 8)]
    [InlineData(-129, 0, 9)]
    [InlineData(0, long.MaxValue, 63)]
    [InlineData(long.MinValue, long.MaxValue, 64)]
    [InlineData(long.MinValue, -1, 64)]
    public void TheNeededWidthIsTheFewestBitsThatHoldTheLowestAndTheHighest(long low, long high, int needed)
    {
        Assert.Equal(needed, PackedSlot.Needed(low, high));
    }

    [Fact]
    public void AnUnsignedSixtyFourBitRangeNeedsEveryBit()
    {
        Assert.Equal(64, PackedSlot.Needed(0, ulong.MaxValue));
        Assert.Equal(ulong.MaxValue, new PackedSlot(0, 64).Mask);
        Assert.Equal(ulong.MaxValue, new PackedSlot(0, 64).Placed);
        Assert.Equal((Int128)ulong.MaxValue, new PackedSlot(0, 64).Value(ulong.MaxValue));
        Assert.Equal((Int128)(-1), new PackedSlot(0, 64, Signed: true).Value(ulong.MaxValue));
    }
}
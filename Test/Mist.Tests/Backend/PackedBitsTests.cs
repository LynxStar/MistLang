using Mist.Backends.CSharpTranspiler.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class PackedBitsTests
{
    [Fact]
    public void ScalarChunksPreserveEveryNeighbourAtEveryAlignmentAndWidth()
    {
        for(var offset = 0; offset < 80; offset++)
        {
            for(var width = 1; width <= 64; width++)
            {
                var mask = ulong.MaxValue >> (64 - width);
                foreach(var number in new[] { 0UL, mask, mask & 0xA55A1234FEDC8901UL })
                {
                    var bytes = Enumerable.Repeat((byte)0xA5, 20).ToArray();
                    PackedBits.Write(ref bytes[0], offset, width, number);
                    Assert.Equal(number, PackedBits.Read(in bytes[0], offset, width));
                    for(var bit = 0; bit < bytes.Length * 8; bit++)
                    {
                        var expected = bit >= offset && bit < offset + width ? (int)((number >> (bit - offset)) & 1)
                            : (0xA5 >> (bit % 8)) & 1;
                        Assert.Equal(expected, (bytes[bit / 8] >> (bit % 8)) & 1);
                    }
                }
            }
        }
    }

    [Fact]
    public void ScalarChunksAllocateNothingAfterWarmup()
    {
        var bytes = new byte[20];
        PackedBits.Write(ref bytes[0], 73, 64, ulong.MaxValue);
        _ = PackedBits.Read(in bytes[0], 73, 64);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for(var i = 0; i < 1000; i++)
        {
            PackedBits.Write(ref bytes[0], 73, 64, (ulong)i);
            _ = PackedBits.Read(in bytes[0], 73, 64);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
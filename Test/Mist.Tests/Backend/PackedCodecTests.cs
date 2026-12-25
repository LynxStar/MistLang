using System.Numerics;
using Mist.Backends.CSharpTranspiler.Runtime;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedCodecTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(63)]
    [InlineData(73)]
    public void WritingAWholeNumberChangesOnlyItsAssignedBits(int offset)
    {
        foreach(var width in new[] { 8, 16, 32, 64 })
        {
            foreach(var number in new[] { BigInteger.Zero, (BigInteger.One << width) - 1 })
            {
                var bytes = Enumerable.Repeat((byte)0xA5, 32).ToArray();
                var before = (byte[])bytes.Clone();
                var shape = Scalar(width, "integer");
                MistPacked.Write(ref bytes[0], bytes.Length, offset, shape, (ulong)number);
                Assert.Equal((ulong)number, MistPacked.Read<ulong>(in bytes[0], bytes.Length, offset, shape));
                for(var bit = 0; bit < bytes.Length * 8; bit++)
                {
                    if(bit < offset || bit >= offset + width)
                    {
                        Assert.Equal(before[bit / 8] & (1 << (bit % 8)), bytes[bit / 8] & (1 << (bit % 8)));
                    }
                }
            }
        }
    }

    [Fact]
    public void RealValuesKeepTheirBitsAcrossByteBoundaries()
    {
        var bytes = new byte[40];
        var single = Scalar(32, "float");
        MistPacked.Write(ref bytes[0], bytes.Length, 3, single, float.MinValue);
        Assert.Equal(float.MinValue, MistPacked.Read<float>(in bytes[0], bytes.Length, 3, single));
        var real = Scalar(64, "double");
        MistPacked.Write(ref bytes[0], bytes.Length, 37, real, double.MaxValue);
        Assert.Equal(double.MaxValue, MistPacked.Read<double>(in bytes[0], bytes.Length, 37, real));
        var fraction = Scalar(128, "decimal");
        MistPacked.Write(ref bytes[0], bytes.Length, 103, fraction, decimal.MinValue);
        Assert.Equal(decimal.MinValue, MistPacked.Read<decimal>(in bytes[0], bytes.Length, 103, fraction));
        Assert.Equal(double.MaxValue, MistPacked.Read<double>(in bytes[0], bytes.Length, 37, real));
        Assert.Equal(float.MinValue, MistPacked.Read<float>(in bytes[0], bytes.Length, 3, single));
    }

    [Fact]
    public void SignedNarrowValuesAreSignExtended()
    {
        var bytes = new byte[4];
        var shape = Scalar(3, "integer") with { Signed = true };
        MistPacked.Write(ref bytes[0], bytes.Length, 7, shape, -4);
        Assert.Equal(-4, MistPacked.Read<int>(in bytes[0], bytes.Length, 7, shape));
        MistPacked.Write(ref bytes[0], bytes.Length, 7, shape, 3);
        Assert.Equal(3, MistPacked.Read<int>(in bytes[0], bytes.Length, 7, shape));
    }

    [Fact]
    public void AllZeroStorageReadsAnEnumsDeclaredDefault()
    {
        var bytes = new byte[4];
        var shape = Scalar(9, "enum") with
        {
            Zero = "200",
            Variants = [new MistPacked.Variant("Ok", "200"), new MistPacked.Variant("Missing", "404")],
        };
        Assert.Equal(Code.Ok, MistPacked.Read<Code>(in bytes[0], bytes.Length, 3, shape));
        MistPacked.Write(ref bytes[0], bytes.Length, 3, shape, Code.Missing);
        Assert.Equal(Code.Missing, MistPacked.Read<Code>(in bytes[0], bytes.Length, 3, shape));
        Assert.Equal(404UL, MistPacked.Number(Code.Missing, shape));
        Assert.Equal(Code.Missing, MistPacked.From<Code>(404, shape));
        Assert.Null(MistPacked.From<Code>(405, shape));
    }

    [Fact]
    public void EqualHeldValuesKeepTheirNamedVariantsAndOrdinalNumbers()
    {
        var bytes = new byte[1];
        var shape = Scalar(2, "enum") with
        {
            Zero = "1",
            Variants = [new MistPacked.Variant("A", "0"), new MistPacked.Variant("B", "1"), new MistPacked.Variant("C", "2")],
        };
        Assert.Equal(0, MistPacked.Read<EqualNumbers>(in bytes[0], bytes.Length, 3, shape).Position);
        MistPacked.Write(ref bytes[0], bytes.Length, 3, shape, EqualNumbers.A);
        Assert.Equal(2, MistPacked.Read<EqualNumbers>(in bytes[0], bytes.Length, 3, shape).Position);
        MistPacked.Write(ref bytes[0], bytes.Length, 3, shape, EqualNumbers.C);
        Assert.Equal(1, MistPacked.Read<EqualNumbers>(in bytes[0], bytes.Length, 3, shape).Position);
        Assert.Equal(2UL, MistPacked.Number(EqualNumbers.C, shape));
        Assert.Equal(1, MistPacked.From<EqualNumbers>(2, shape)?.Position);
    }

    [Fact]
    public void EqualityAndHashingIgnoreTheSignOfZeroButNaNDoesNotEqualItself()
    {
        var shape = Scalar(64, "double");
        Assert.True(MistPacked.Equal(0.0, -0.0, shape));
        Assert.Equal(MistPacked.Hash(0.0, shape), MistPacked.Hash(-0.0, shape));
        Assert.False(MistPacked.Equal(double.NaN, double.NaN, shape));
    }

    private static MistPacked.Shape Scalar(int bits, string kind)
    {
        return new MistPacked.Shape(kind, bits, false, "0", [], [], []);
    }

    private readonly struct EqualNumbers(byte position) : IEquatable<EqualNumbers>
    {
        private byte numberλ { get; } = position;
        public int Position => numberλ;
        public static readonly EqualNumbers A = new(2);
        public static readonly EqualNumbers B = new(0);
        public static readonly EqualNumbers C = new(1);
        public bool Equals(EqualNumbers other)
        {
            return true;
        }

        public override bool Equals(object? other)
        {
            return other is EqualNumbers value && Equals(value);
        }

        public override int GetHashCode()
        {
            return 0;
        }
    }

    public enum Code { Ok = 200, Missing = 404 }
}
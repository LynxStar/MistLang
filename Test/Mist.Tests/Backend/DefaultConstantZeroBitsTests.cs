using Mist.Backends.CSharpTranspiler.Lowering;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class DefaultConstantZeroBitsTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(int.MinValue, false)]
    [InlineData(1, false)]
    public void SingleConstant_HasZeroStorageOnlyWhenEveryBitIsClear(int bits, bool expected)
    {
        Assert.Equal(expected, DefaultConstant.IsZero(BitConverter.Int32BitsToSingle(bits)));
    }

    [Theory]
    [InlineData(0, false, (byte)0, true)]
    [InlineData(0, true, (byte)0, false)]
    [InlineData(0, false, (byte)1, false)]
    [InlineData(1, false, (byte)0, false)]
    public void DecimalConstant_HasZeroStorageOnlyWhenCoefficientSignAndScaleAreClear(int coefficient, bool negative, byte scale, bool expected)
    {
        var constant = new decimal(coefficient, 0, 0, negative, scale);

        Assert.Equal(expected, DefaultConstant.IsZero(constant));
    }

    [Fact]
    public void PositiveNonzeroDoubleConstant_DoesNotHaveZeroStorage()
    {
        Assert.False(DefaultConstant.IsZero(double.Epsilon));
    }
}
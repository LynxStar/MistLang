using System.Numerics;
using Mist.ProgramModel.Construction.Binding;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PackedEnumAllocationTests
{
    [Theory]
    [InlineData(8, 8)]
    [InlineData(9, 16)]
    [InlineData(17, 32)]
    [InlineData(33, 64)]
    public void StorageUsesTheSmallestContainer(int width, int expected)
    {
        Assert.Equal(expected, PackedEnumAllocation.Storage(width));
    }

    [Theory]
    [InlineData(64, 63, true)]
    [InlineData(64, 64, false)]
    [InlineData(65, 0, false)]
    [InlineData(0, 0, false)]
    public void BoxingRequiresBothWidthAndValueToFit(int width, int bit, bool expected)
    {
        Assert.Equal(expected, PackedEnumAllocation.CanBox(width, BigInteger.One << bit));
    }
}
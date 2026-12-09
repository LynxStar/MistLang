using Mist.Backends.CSharpTranspiler.AmbientProvider;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class ClrRangeSliceProjectionTests
{
    [Fact]
    public void OnlyTheClrTwoValueIntInstanceShapeProvidesImplicitRangeIndexing()
    {
        Assert.All(typeof(Memory<>).GetMethods().Where(method => method.Name == "Slice"),
            method => Assert.Equal(method.GetParameters().Length == 2, MethodProjector.IsRangeSlice(method)));

        Assert.All(typeof(OtherShapes).GetMethods().Where(method => method.Name == "Slice"),
            method => Assert.False(MethodProjector.IsRangeSlice(method)));
    }

    private sealed class OtherShapes(int offset)
    {
        public int Slice(long start, long length)
        {
            return (int)(start + length) + offset;
        }

        public int Slice(int start, ref int length)
        {
            return start + length + offset;
        }

        public static int Slice(int start, int length)
        {
            return start + length;
        }

        public int Slice<T>(int start, int length)
        {
            return start + length + offset;
        }

        public int Slice(int start, int length, int extra)
        {
            return start + length + extra + offset;
        }
    }
}
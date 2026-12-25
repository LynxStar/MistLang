namespace Mist.Backends.CSharpTranspiler.Runtime;

internal static class PackedBits
{
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static ulong Read(in byte first, long offset, int width)
    {
        ref var start = ref System.Runtime.CompilerServices.Unsafe.AsRef(in first);
        var index = (nint)(offset >> 3);
        var shift = (int)(offset & 7);
        var count = Math.Min(width, 8 - shift);
        var value = (ulong)((System.Runtime.CompilerServices.Unsafe.Add(ref start, index) >> shift) & ((1 << count) - 1));
        for(var done = count; done < width; done += count)
        {
            count = Math.Min(8, width - done);
            value |= (System.Runtime.CompilerServices.Unsafe.Add(ref start, ++index) & ((1UL << count) - 1)) << done;
        }

        return value;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static void Write(ref byte first, long offset, int width, ulong value)
    {
        var index = (nint)(offset >> 3);
        var shift = (int)(offset & 7);
        var count = Math.Min(width, 8 - shift);
        var mask = ((1 << count) - 1) << shift;
        ref var start = ref System.Runtime.CompilerServices.Unsafe.Add(ref first, index);
        start = (byte)((start & ~mask) | (((int)value << shift) & mask));
        for(var done = count; done < width; done += count)
        {
            count = Math.Min(8, width - done);
            mask = (1 << count) - 1;
            ref var next = ref System.Runtime.CompilerServices.Unsafe.Add(ref first, ++index);
            next = (byte)((next & ~mask) | ((int)(value >> done) & mask));
        }
    }
}
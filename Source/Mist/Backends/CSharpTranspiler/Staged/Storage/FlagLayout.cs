using System.Collections.Immutable;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed record FlagLayout(int Size, ImmutableArray<int> Offsets)
{
    public static FlagLayout Choose(FlagValues flags)
    {
        var size = (flags.Width + 7) / 8;
        if(size > ushort.MaxValue)
        {
            throw new UnsupportedConstructException($"packed enum occupying {size} bytes");
        }

        var mask = flags.Mask.ToByteArray(isUnsigned: true);
        return new FlagLayout((int)size, [.. Enumerable.Range(0, mask.Length).Where(i => mask[i] != 0)]);
    }

    public static byte Byte(BigInteger value, int offset)
    {
        return (byte)((value >> (offset * 8)) & byte.MaxValue);
    }
}
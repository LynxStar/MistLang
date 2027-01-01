using System.Collections.Immutable;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record PackedRegionLayout(int Size, bool Whole, bool Numeric, ImmutableArray<PackedComponent> Components)
{
    public static int ByteCount(BigInteger bits)
    {
        var size = BigInteger.Max(1, (bits + 7) / 8);
        return size <= ushort.MaxValue ? (int)size : throw new UnsupportedConstructException($"packed region occupying {size} bytes");
    }
}

internal sealed record PackedComponent(string Name, CsType Type, ImmutableArray<PackedLeaf> Leaves);

internal sealed record PackedPartPath(string Name, CsType Type, CsType? Wrapper);

internal sealed record PackedLeaf(ImmutableArray<PackedPartPath> Path, IMistType Source, CsType Type, int Offset, int Width, string Kind, bool Signed,
    BigInteger Default, ImmutableArray<(string Name, BigInteger Number)> Variants, ImmutableArray<PackedRange> Ranges)
{
    public BigInteger Mask => (BigInteger.One << Width) - 1;
}

internal sealed record PackedRange(object Low, object High, bool IncludesLow = true, bool IncludesHigh = true);
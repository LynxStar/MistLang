namespace Mist.ProgramAnalysis.Packed;

/// <summary>
/// The bits one packed field takes in its group's storage, and the only arithmetic that reads or writes them.
/// A field is stored as the difference from its default, so that clear storage holds every default:
/// <see cref="DefaultBits"/> is exclusive-ored in on the way in and on the way out.
/// </summary>
internal readonly record struct PackedSlot(int Offset, int Width, bool Signed = false, ulong DefaultBits = 0)
{
    public ulong Mask => Width >= 64 ? ulong.MaxValue : (1UL << Width) - 1;

    public ulong Placed => Mask << Offset;

    public ulong Bits(Int128 value)
    {
        return unchecked((ulong)value) & Mask;
    }

    public Int128 Value(ulong bits)
    {
        return Signed && Width < 64 && (bits >> (Width - 1)) != 0 ? (Int128)bits - ((Int128)1 << Width) : Signed ? (long)bits : bits;
    }

    public ulong Read(ulong storage)
    {
        return ((storage >> Offset) & Mask) ^ DefaultBits;
    }

    public ulong Write(ulong storage, ulong bits)
    {
        return (storage & ~Placed) | (((bits & Mask) ^ DefaultBits) << Offset);
    }

    public Int128 Lowest => Signed ? -((Int128)1 << (Width - 1)) : 0;

    public Int128 Highest => Signed ? ((Int128)1 << (Width - 1)) - 1 : ((Int128)1 << Width) - 1;

    public static int Needed(Int128 low, Int128 high)
    {
        var width = 1;
        while(low < 0 ? low < -((Int128)1 << (width - 1)) || high > ((Int128)1 << (width - 1)) - 1 : high > ((Int128)1 << width) - 1)
        {
            width++;
        }

        return width;
    }
}
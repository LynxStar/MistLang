using System.Numerics;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A member's constant as a function of the flags the enum owns, which '~' needs and which are known only after
/// every member is read. <see cref="At"/> is null where the value has more bits than the limit. <see cref="Numbers"/>
/// are the bits its numbers name, and <see cref="Used"/> those of them written in this constant and not in an earlier member.
/// </summary>
internal sealed record PackedFlagFormula(
    Func<BigInteger, BigInteger?> At,
    Func<BigInteger, BigInteger> Numbers,
    Func<BigInteger, BigInteger> Used) : IPackedFormula
{
    public BigInteger? Evaluate(BigInteger mask)
    {
        return At(mask);
    }

    public BigInteger Named(BigInteger mask)
    {
        return Numbers(mask);
    }

    public BigInteger Local(BigInteger mask)
    {
        return Used(mask);
    }

    public static PackedFlagFormula Number(BigInteger bits)
    {
        return new PackedFlagFormula(_ => bits, _ => bits, _ => bits);
    }

    public PackedFlagFormula Referenced()
    {
        return this with { Used = _ => BigInteger.Zero };
    }

    public PackedFlagFormula Complemented()
    {
        return this with { At = owned => owned & ~At(owned) };
    }

    public PackedFlagFormula With(PackedFlagFormula right, Func<BigInteger, BigInteger, BigInteger> combine)
    {
        return new PackedFlagFormula(
            owned => At(owned) is { } left && right.At(owned) is { } other ? combine(left, other) : null,
            owned => Numbers(owned) | right.Numbers(owned),
            owned => Used(owned) | right.Used(owned));
    }

    public PackedFlagFormula Shifted(PackedFlagFormula count, bool forward, int limit)
    {
        return new PackedFlagFormula(
            owned => At(owned) is { } value && count.At(owned) is { } by ? shift(value, by) : null,
            owned => within(Numbers(owned), owned),
            owned => within(Used(owned), owned));

        BigInteger? shift(BigInteger value, BigInteger by)
        {
            if(value.IsZero || (!forward && by >= value.GetBitLength()))
            {
                return BigInteger.Zero;
            }

            return !forward ? value >> (int)by : by + value.GetBitLength() > limit ? null : value << (int)by;
        }

        BigInteger within(BigInteger bits, BigInteger owned)
        {
            if(count.At(owned) is not { } by || (forward && by >= limit))
            {
                return BigInteger.Zero;
            }

            var held = forward && by + bits.GetBitLength() > limit ? bits & ((BigInteger.One << (limit - (int)by)) - 1) : bits;
            return shift(held, by)!.Value;
        }
    }

    public BigInteger Turned(BigInteger owned, BigInteger numbers)
    {
        return (At(owned) ?? BigInteger.Zero) & numbers;
    }
}
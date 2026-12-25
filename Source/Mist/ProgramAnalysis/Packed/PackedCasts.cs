using System.Numerics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal static class PackedCasts
{
    public static IMistType? Packed(IMistType from, IMistType to)
    {
        from = PackedStorage.Unwrap(from);
        to = PackedStorage.Unwrap(to);
        return PackedStorage.IsPacked(from) && IntegralConstant.IsIntegral(to) ? from
            : PackedStorage.IsPacked(to) && IntegralConstant.IsIntegral(from) ? to : null;
    }

    public static int Width(IMistType number)
    {
        return PackedShape.Natural(PackedStorage.Unwrap(number).FullyQualifiedName);
    }

    public static string? Refusal(IMistType from, IMistType to)
    {
        if(Packed(from, to) is not { } packed)
        {
            return null;
        }

        var owner = (packed as ConstructedType)?.Definition ?? packed;
        var region = ((MemberType)owner).PackedRegions.Find(region => region.WholeType)!;
        if(region.Length is not { } length)
        {
            return "A numeric cast requires a written packed length in bytes";
        }

        if(length > 8)
        {
            return "A numeric cast requires a packed length of at most 8 bytes";
        }

        if(ProgramModel.Construction.Binding.TypeParameterOccurrences.In(packed).Count > 0)
        {
            return null;
        }

        var layout = PackedLayout.Of(packed);
        if(layout.UsedBits < length * 8)
        {
            var remaining = length * 8 - layout.UsedBits;
            return $"The packed fields leave {remaining} bits unfilled; add '_ : {remaining};'";
        }

        if(!PackedStorage.IsPacked(from))
        {
            return null;
        }

        var bits = (int)length * 8;
        return Width(to) < bits ? $"The number type needs at least {bits} bits for this packed length"
            : HoldsEvery(to, bits) ? null
            : $"A packed length of {length} bytes holds numbers that '{TypeDisplay.Mist(to)}' does not allow; cast to '{TypeDisplay.Mist(PackedStorage.Unwrap(to))}' and narrow the result with a pattern";
    }

    private static bool HoldsEvery(IMistType number, int bits)
    {
        if(Requirement.Refined(number) is null)
        {
            return true;
        }

        var signed = Width(number) == bits && PackedShape.Of(PackedStorage.Unwrap(number)).Signed;
        var low = signed ? -(BigInteger.One << (bits - 1)) : BigInteger.Zero;
        var high = (BigInteger.One << (signed ? bits - 1 : bits)) - 1;
        return PackedShape.Of(number).Ranges?.Any(range => range.Low <= low && high <= range.High) == true;
    }
}
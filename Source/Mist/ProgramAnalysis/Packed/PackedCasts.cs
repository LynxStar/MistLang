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

        var number = PackedStorage.IsPacked(from) ? to : from;
        return PackedStorage.IsPacked(from) && PackedShape.Natural(number.FullyQualifiedName) < length * 8
            ? $"The number type needs at least {length * 8} bits for this packed length" : null;
    }
}
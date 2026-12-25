using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class PackedEnumNumbers
{
    public static EnumType? Of(IMistType from, IMistType to)
    {
        from = PackedStorage.Unwrap(from);
        to = PackedStorage.Unwrap(to);
        return IntegralConstant.IsIntegral(from) && EnumClosings.Declared(to) is { Packing: not null } incoming ? incoming
            : IntegralConstant.IsIntegral(to) && EnumClosings.Declared(from) is { Packing: not null } outgoing ? outgoing : null;
    }

    public static string? Refusal(IMistType from, IMistType to)
    {
        var flags = Of(from, to);
        if(flags is null)
        {
            return null;
        }

        if(!flags.HasFlagBacking && flags.Packing!.Length is null)
        {
            return "Write a backing type to convert this packed enum to or from a number";
        }

        if(flags.FlagWidth > 64)
        {
            return "A packed enum longer than eight bytes cannot convert to or from a number";
        }

        var number = IntegralConstant.IsIntegral(PackedStorage.Unwrap(from)) ? from : to;
        return !flags.HasFlagBacking && BitwiseOperators.Width(number) < flags.FlagWidth
            ? $"The number must have at least {flags.FlagWidth} bits to hold this packed enum's length" : null;
    }
}
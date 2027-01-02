using System.Globalization;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class IntegerLiteralValues
{
    public static object? Read(string lexeme)
    {
        if(Parse(lexeme) is not (var magnitude, var unsigned, var wide))
        {
            return null;
        }

        return (unsigned, wide) switch
        {
            (false, false) when magnitude <= int.MaxValue => (int)magnitude,
            (_, false) when magnitude <= uint.MaxValue => (uint)magnitude,
            (false, _) when magnitude <= long.MaxValue => (long)magnitude,
            _ => magnitude,
        };
    }

    public static object? ReadNegated(string lexeme)
    {
        return Parse(lexeme) switch
        {
            (2147483648, false, false) => int.MinValue,
            (9223372036854775808, false, _) => long.MinValue,
            _ => null,
        };
    }

    public static bool NegatesToLong(string lexeme)
    {
        return Parse(lexeme) is ( > int.MaxValue and <= uint.MaxValue, false, false);
    }

    public static int? Length(string lexeme)
    {
        return Parse(lexeme) is (var length, _, _) && length <= int.MaxValue ? (int)length : null;
    }

    private static (ulong Magnitude, bool Unsigned, bool Wide)? Parse(string lexeme)
    {
        var style = Radix(lexeme);
        var digits = style == NumberStyles.None ? lexeme : lexeme[2..];
        var suffixAt = digits.IndexOfAny(['u', 'U', 'l', 'L']);
        var suffix = suffixAt < 0 ? "" : digits[suffixAt..];
        var text = (suffixAt < 0 ? digits : digits[..suffixAt]).Replace("_", "", StringComparison.Ordinal);

        return ulong.TryParse(text, style, CultureInfo.InvariantCulture, out var magnitude)
            ? (magnitude, suffix.Contains('u', StringComparison.OrdinalIgnoreCase), suffix.Contains('l', StringComparison.OrdinalIgnoreCase))
            : null;
    }

    private static NumberStyles Radix(string lexeme)
    {
        if(lexeme.Length < 3 || lexeme[0] != '0')
        {
            return NumberStyles.None;
        }

        return lexeme[1] switch
        {
            'x' or 'X' => NumberStyles.AllowHexSpecifier,
            'b' or 'B' => NumberStyles.AllowBinarySpecifier,
            _ => NumberStyles.None,
        };
    }
}
using System.Globalization;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal enum RealLiteralKind : byte
{
    Double,
    Single,
    Decimal
}

internal readonly struct RealLiteralValue
{
    public object? Value { get; }
    public RealLiteralKind Kind { get; }

    public RealLiteralValue(object? value, RealLiteralKind kind)
    {
        Value = value;
        Kind = kind;
    }
}

internal static class RealLiteralValues
{
    public static RealLiteralValue Read(string lexeme)
    {
        var digits = lexeme.Replace("_", "", StringComparison.Ordinal);
        var number = digits.TrimEnd('m', 'M', 'f', 'F', 'd', 'D');
        var suffix = char.ToUpperInvariant(digits[^1]);
        if(suffix == 'M')
        {
            return new RealLiteralValue(decimal.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? m : null, RealLiteralKind.Decimal);
        }

        if(suffix == 'F')
        {
            if(float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && float.IsFinite(f))
            {
                return new RealLiteralValue(f, RealLiteralKind.Single);
            }

            return new RealLiteralValue(null, RealLiteralKind.Single);
        }

        if(double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
        {
            return new RealLiteralValue(d, RealLiteralKind.Double);
        }

        return new RealLiteralValue(null, RealLiteralKind.Double);
    }
}
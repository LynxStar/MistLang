using System.Globalization;

namespace Mist.Backends.CSharpTranspiler.Runtime;

internal static class TextOperations
{
    public static IFormatProvider Provider(IFormatProvider? provider)
    {
        return provider ?? CultureInfo.InvariantCulture;
    }

    public static IEnumerable<string?> Strings<T>(IEnumerable<T> values)
    {
        return values.Select(value =>
        {
            var saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        });
    }
}
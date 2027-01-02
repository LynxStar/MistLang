using System.Globalization;

namespace Mist.Common.Diagnostics;

internal static class TemplateName
{
    public static bool IsIndex(string name)
    {
        return name.All(char.IsAsciiDigit);
    }

    public static int? IndexOf(string name)
    {
        return int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : null;
    }

    public static bool IsValid(string name)
    {
        if(name.Length == 0)
        {
            return false;
        }

        if(IsIndex(name))
        {
            return IndexOf(name) is not null;
        }

        return !char.IsAsciiDigit(name[0]) && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
    }
}
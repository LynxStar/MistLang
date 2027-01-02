using System.Globalization;

namespace Mist.ProgramModel.Model.Members;

internal static class SpreadProjectionName
{
    public static int? IndexOf(string stem, string name)
    {
        if(name.Length <= stem.Length || !name.StartsWith(stem, StringComparison.Ordinal))
        {
            return null;
        }

        var suffix = name.AsSpan(stem.Length);
        return suffix[0] is >= '1' and <= '9' && int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? index
            : null;
    }
}
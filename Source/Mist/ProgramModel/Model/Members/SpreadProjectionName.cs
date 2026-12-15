using System.Globalization;

namespace Mist.ProgramModel.Model.Members;

internal static class SpreadProjectionName
{
    public static bool TryGetIndex(string stem, string name, out int index)
    {
        index = 0;
        if(name.Length <= stem.Length || !name.StartsWith(stem, StringComparison.Ordinal))
        {
            return false;
        }

        var suffix = name.AsSpan(stem.Length);
        return suffix[0] is >= '1' and <= '9'
            && int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }
}
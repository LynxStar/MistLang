using System.Text.RegularExpressions;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ExtensionWords
{
    public static IReadOnlySet<string>? Of(string? source)
    {
        if(source is string text)
        {
            var words = new HashSet<string>(StringComparer.Ordinal);
            var matches = Regex.Matches(text, "\\w+");
            for(var i = 0; i < matches.Count; i++)
            {
                _ = words.Add(matches[i].Value);
            }

            return words;
        }

        return null;
    }
}
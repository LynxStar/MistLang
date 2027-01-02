using System.Text;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

internal static class CarrierName
{
    public static string For(IMistType receiver, string? sourcePath, int ordinal, ISourcePaths paths)
    {
        var stem = Sanitize(paths.StemOf(sourcePath ?? ""));
        return $"{Sanitize(TypeSpelling.StripArity(receiver.Name))}Extensions_{stem}_{ordinal}";
    }

    /// <summary>
    /// Characters C# cannot carry are dropped rather than replaced, which keeps the name unique per
    /// receiver spelling.
    /// </summary>
    private static string Sanitize(string name)
    {
        var kept = new StringBuilder(name.Length);
        foreach(var character in name)
        {
            if(char.IsLetterOrDigit(character) || character == '_')
            {
                _ = kept.Append(character);
            }
        }

        var text = kept.ToString();
        if(text.Length == 0)
        {
            return "X";
        }

        return char.IsDigit(text[0]) ? "_" + text : text;
    }
}
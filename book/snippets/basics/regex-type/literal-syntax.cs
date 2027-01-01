#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.Text.RegularExpressions.Regex digits = new System.Text.RegularExpressions.Regex("\\d+", (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        Console.WriteLine(("pattern=" + digits.ToString()));
        Console.WriteLine(("matches_123=" + MistText.Format(digits.IsMatch("123"))));
        Console.WriteLine(("matches_abc=" + MistText.Format(digits.IsMatch("abc"))));
        return 0;
    }
}

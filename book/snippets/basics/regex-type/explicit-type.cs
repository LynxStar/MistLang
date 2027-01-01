#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.Text.RegularExpressions.Regex letters = new System.Text.RegularExpressions.Regex("[a-zA-Z]+", (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        Console.WriteLine(("pattern=" + letters.ToString()));
        Console.WriteLine(("matches_Hello=" + MistText.Format(letters.IsMatch("Hello"))));
        Console.WriteLine(("matches_123=" + MistText.Format(letters.IsMatch("123"))));
        return 0;
    }
}

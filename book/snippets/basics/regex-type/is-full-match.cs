#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.Text.RegularExpressions.Regex fullDigits = new System.Text.RegularExpressions.Regex("\\d{3}", (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        Console.WriteLine(("fullmatch_123=" + MistText.Format(new System.Text.RegularExpressions.Regex((("\\A(?:" + fullDigits.ToString()) + "(?#\n(?#))\\z"), (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant)).IsMatch("123"))));
        Console.WriteLine(("fullmatch_1234=" + MistText.Format(new System.Text.RegularExpressions.Regex((("\\A(?:" + fullDigits.ToString()) + "(?#\n(?#))\\z"), (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant)).IsMatch("1234"))));
        Console.WriteLine(("fullmatch_12=" + MistText.Format(new System.Text.RegularExpressions.Regex((("\\A(?:" + fullDigits.ToString()) + "(?#\n(?#))\\z"), (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant)).IsMatch("12"))));
        Console.WriteLine(("fullmatch_abc=" + MistText.Format(new System.Text.RegularExpressions.Regex((("\\A(?:" + fullDigits.ToString()) + "(?#\n(?#))\\z"), (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant)).IsMatch("abc"))));
        return 0;
    }
}

#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.Text.RegularExpressions.Regex wordPattern = new System.Text.RegularExpressions.Regex("\\bcat\\b", (System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        Console.WriteLine(("cat_in_the_cat_sat=" + MistText.Format(wordPattern.IsMatch("the cat sat"))));
        Console.WriteLine(("cat_in_concatenate=" + MistText.Format(wordPattern.IsMatch("concatenate"))));
        Console.WriteLine(("cat_in_cat=" + MistText.Format(wordPattern.IsMatch("cat"))));
        return 0;
    }
}

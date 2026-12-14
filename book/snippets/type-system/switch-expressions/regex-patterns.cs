using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        string input = "hello";
        string category = input switch { var __e1 when global::System.Text.RegularExpressions.Regex.IsMatch(__e1, "\\A(?:" + "^\\d+$" + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant) => "number", var __e2 when global::System.Text.RegularExpressions.Regex.IsMatch(__e2, "\\A(?:" + "^[a-z]+$" + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant) => "lowercase", var __e3 when global::System.Text.RegularExpressions.Regex.IsMatch(__e3, "\\A(?:" + "^[A-Z]+$" + "(?#\n(?#))\\z", global::System.Text.RegularExpressions.RegexOptions.CultureInvariant) => "uppercase", var _ => "other" };
        global::System.Console.WriteLine($"'{input}' is {category}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

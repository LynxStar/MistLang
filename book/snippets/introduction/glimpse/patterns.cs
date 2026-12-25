using Standard;

namespace Patterns;

public class Program
{
    public static string Validate(string text)
    {
        {
            if ((text is string and var __e1 and var code && System.Text.RegularExpressions.Regex.IsMatch(__e1, "\\A(?:" + "[A-Z]{3}" + "(?#\n(?#))\\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
            {
                return code;
            }
        }
        return "Invalid airport code";
    }

    public static void Main()
    {
        System.Console.WriteLine(Validate("LHR"));
        System.Console.WriteLine(Validate("LH1"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

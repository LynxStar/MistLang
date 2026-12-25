using Standard;

namespace Services;

public class Program
{
    public static string Describe(Union_Int32_String service)
    {
        return service switch { { AsInt32OrNull: int and > 0 and <= 65535 and var port } => System.FormattableString.Invariant($"Port {port}"), { AsStringOrNull: string and var __e1 and var name } when System.Text.RegularExpressions.Regex.IsMatch(__e1, "\\A(?:" + "[a-z]+" + "(?#\n(?#))\\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant) => name };
    }

    public static void Main()
    {
        System.Console.WriteLine(Describe(443));
        System.Console.WriteLine(Describe("https"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

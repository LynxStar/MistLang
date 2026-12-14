using global::Standard;

namespace PurityCulture;

public class Program
{
    public static string Shout(string s)
    {
        return s.ToUpperInvariant();
    }

    public static string Price(double amount)
    {
        return global::System.FormattableString.Invariant($"{amount} EUR");
    }

    public static int Parsed(string digits)
    {
        return global::System.Convert.ToInt32(digits, global::System.Globalization.CultureInfo.InvariantCulture) + 1;
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine($"Shout(istanbul)={Shout("istanbul")}");
        global::System.Console.WriteLine($"Price(1.5)={Price(1.5)}");
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Parsed(41)={Parsed("41")}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

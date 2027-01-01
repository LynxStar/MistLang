#nullable enable annotations
using Console = System.Console;
using Convert = System.Convert;
using CultureInfo = System.Globalization.CultureInfo;
namespace PurityCulture;
public class Program
{
    public static string Shout(string s)
    {
        return s.ToUpperInvariant();
    }
    public static string Price(double amount)
    {
        return (MistText.Format(amount) + " EUR");
    }
    public static int Parsed(string digits)
    {
        return (Convert.ToInt32(digits, CultureInfo.InvariantCulture) + 1);
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("Shout(istanbul)=" + Program.Shout("istanbul")));
        Console.WriteLine(("Price(1.5)=" + Program.Price(1.5D)));
        Console.WriteLine(("Parsed(41)=" + MistText.Format(Program.Parsed("41"))));
    }
}

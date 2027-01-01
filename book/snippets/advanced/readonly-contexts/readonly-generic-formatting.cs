#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static string Label(Celsius value)
    {
        return (("[" + MistText.Format(value)) + "]");
    }
    public static string Label(int value)
    {
        return (("[" + MistText.Format(value)) + "]");
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(Program.Label(new Celsius(21.5D)));
        Console.WriteLine(Program.Label(7));
    }
}

#nullable enable annotations
namespace Snippet;
public class Celsius : System.IFormattable
{
    public double Degrees;
    public Celsius(double degrees)
    {
        this.Degrees = degrees;
    }
    public string ToString(string? format, System.IFormatProvider? provider)
    {
        return (MistText.Format(this.Degrees) + " C");
    }
}

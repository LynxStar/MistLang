#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Celsius boiling = new Celsius(100D);
        Fahrenheit f = ((Fahrenheit)boiling);
        Console.WriteLine((MistText.Format(f.Degrees) + " F"));
    }
}

#nullable enable annotations
namespace Snippet;
public struct Celsius
{
    public double Degrees;
    public Celsius(double degrees)
    {
        this.Degrees = degrees;
    }
    public static explicit operator Fahrenheit(Celsius c)
    {
        return new Fahrenheit((((c.Degrees * 9D) / 5D) + 32D));
    }
}

#nullable enable annotations
namespace Snippet;
public struct Fahrenheit
{
    public double Degrees;
    public Fahrenheit(double degrees)
    {
        this.Degrees = degrees;
    }
}

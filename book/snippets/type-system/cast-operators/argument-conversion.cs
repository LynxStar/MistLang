#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void PrintTemperature(Fahrenheit f)
    {
        Console.WriteLine(("Temperature: " + f.Describe()));
    }
    public static void Main(string[] args)
    {
        Celsius freezing = new Celsius(0D);
        Program.PrintTemperature(((Fahrenheit)freezing));
    }
}

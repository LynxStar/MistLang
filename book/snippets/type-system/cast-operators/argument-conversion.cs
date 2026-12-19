using Standard;

namespace Snippet;

public class Program
{
    private static void PrintTemperature(Fahrenheit f)
    {
        System.Console.WriteLine($"Temperature: {f.Describe()}");
    }

    public static void Main(string[] args)
    {
        Celsius freezing = new Celsius(0.0);
        PrintTemperature(((Fahrenheit)(freezing)));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

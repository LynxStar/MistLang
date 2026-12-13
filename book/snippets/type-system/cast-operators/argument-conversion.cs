using global::Standard;

namespace Snippet;

public class Program
{
    private static void PrintTemperature(global::Snippet.Fahrenheit f)
    {
        global::System.Console.WriteLine($"Temperature: {f.Describe()}");
    }

    public static void Main(string[] args)
    {
        global::Snippet.Celsius freezing = new global::Snippet.Celsius(0.0);
        PrintTemperature(((global::Snippet.Fahrenheit)(freezing)));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

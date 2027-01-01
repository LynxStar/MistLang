#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Celsius boiling = new Celsius(100D);
        Fahrenheit boilingF = ((Fahrenheit)boiling);
        Console.WriteLine(boilingF.Describe());
    }
}

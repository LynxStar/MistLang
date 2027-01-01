#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Celsius body = new Celsius(37D);
        Kelvin bodyK = ((Kelvin)body);
        Console.WriteLine(bodyK.Describe());
    }
}

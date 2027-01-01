#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, int> doubler = (int x) =>
        {
            return (x * 2);
        };
        System.Func<int, int, int> adder = (int x, int y) =>
        {
            return (x + y);
        };
        System.Func<string> greeter = () =>
        {
            return "Hello, Mist!";
        };
        Console.WriteLine(("doubler(5)=" + MistText.Format(doubler(5))));
        Console.WriteLine(("adder(3,4)=" + MistText.Format(adder(3, 4))));
        Console.WriteLine(("greeter()=" + greeter()));
    }
}

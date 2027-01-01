#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, int> square = (int x) =>
        {
            return (x * x);
        };
        System.Func<int, int, int> multiply = (int x, int y) =>
        {
            return (x * y);
        };
        System.Func<string> hello = () =>
        {
            return "Hello!";
        };
        Console.WriteLine(("square(6)=" + MistText.Format(square(6))));
        Console.WriteLine(("multiply(3,7)=" + MistText.Format(multiply(3, 7))));
        Console.WriteLine(("hello()=" + hello()));
    }
}

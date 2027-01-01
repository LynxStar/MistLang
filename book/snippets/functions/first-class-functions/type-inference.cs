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
        System.Func<int, int> square = (int x) =>
        {
            return (x * x);
        };
        Console.WriteLine(("doubler(5)=" + MistText.Format(doubler(5))));
        Console.WriteLine(("square(4)=" + MistText.Format(square(4))));
    }
}

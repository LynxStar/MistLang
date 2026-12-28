#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, int, int> add = (int a, int b) =>
        {
            return (a + b);
        };
        Console.WriteLine(("add(10,20)=" + MistText.Format(add(10, 20))));
    }
}

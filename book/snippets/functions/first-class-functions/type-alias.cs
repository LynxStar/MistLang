#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, bool> isEven = (int x) =>
        {
            return ((x % 2) == 0);
        };
        System.Func<int, string> toStr = (int x) =>
        {
            return ("val=" + MistText.Format(x));
        };
        Console.WriteLine(("isEven(4)=" + MistText.Format(isEven(4))));
        Console.WriteLine(("isEven(7)=" + MistText.Format(isEven(7))));
        Console.WriteLine(("toStr(99)=" + toStr(99)));
    }
}

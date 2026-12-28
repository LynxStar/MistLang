#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, string> classify = (int n) =>
        {
            if ((n > 0))
            {
                return "positive";
            }
            if ((n < 0))
            {
                return "negative";
            }
            return "zero";
        };
        Console.WriteLine(("classify(5)=" + classify(5)));
        System.Func<int, string> t8 = classify;
        int t9 = unchecked(-(1));
        Console.WriteLine(("classify(-1)=" + t8(t9)));
        Console.WriteLine(("classify(0)=" + classify(0)));
    }
}

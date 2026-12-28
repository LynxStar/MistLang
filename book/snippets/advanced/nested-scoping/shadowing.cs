#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class ShadowingDemo
{
    public static void Main(string[] args)
    {
        int x = 10;
        Console.WriteLine(("outer x = " + MistText.Format(x)));
        {
            int x_1 = 99;
            Console.WriteLine(("inner x = " + MistText.Format(x_1)));
        }
        Console.WriteLine(("outer x after block = " + MistText.Format(x)));
    }
}

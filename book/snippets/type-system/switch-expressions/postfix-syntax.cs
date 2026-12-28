#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int num = 2;
        int t1 = num;
        string parity = ((t1 == 1) ? "odd" : ((t1 == 2) ? "even" : ((t1 == 3) ? "odd" : "unknown")));
        string t6 = MistText.Format(num);
        string t7 = parity;
        Console.WriteLine(((("num=" + t6) + " parity=") + t7));
    }
}

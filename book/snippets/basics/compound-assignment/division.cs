#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Divisor()
    {
        return 5;
    }
    public static void Main(string[] args)
    {
        int pool = 90;
        int divisor = Program.Divisor();
        if ((divisor > 0))
        {
            pool = (pool / divisor);
        }
        Console.WriteLine(("pool is " + MistText.Format(pool)));
    }
}

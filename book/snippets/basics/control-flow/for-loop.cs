#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int i = 0;
        while ((i < 5))
        {
            Console.WriteLine(("i = " + MistText.Format(i)));
            i = (i + 1);
        }
    }
}

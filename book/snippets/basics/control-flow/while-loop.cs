#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int count = 0;
        while ((count < 3))
        {
            Console.WriteLine(("Count: " + MistText.Format(count)));
            count = (count + 1);
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int score = 85;
        int t1 = score;
        if (((t1 > 0) && (t1 < 100)))
        {
            Console.WriteLine((("Score " + MistText.Format(score)) + " is between 1 and 99"));
        }
    }
}

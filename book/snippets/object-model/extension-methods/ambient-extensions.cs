#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[5];
        t1[0] = 1;
        t1[1] = 2;
        t1[2] = 3;
        t1[3] = 4;
        t1[4] = 5;
        int[] numbers = t1;
        int count = System.Linq.Enumerable.Count<int>(numbers);
        int first = System.Linq.Enumerable.First<int>(numbers);
        Console.WriteLine(("Count: " + MistText.Format(count)));
        Console.WriteLine(("First: " + MistText.Format(first)));
    }
}

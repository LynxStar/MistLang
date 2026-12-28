#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[5];
        t1[0] = 10;
        t1[1] = 20;
        t1[2] = 30;
        t1[3] = 40;
        t1[4] = 50;
        int[] numbers = t1;
        int[] t2 = numbers;
        string label = ((t2.Length == 0) ? "empty" : ((t2.Length == 1) ? "single" : ((t2.Length == 2) ? "pair" : "many")));
        Console.WriteLine(("label=" + label));
    }
}

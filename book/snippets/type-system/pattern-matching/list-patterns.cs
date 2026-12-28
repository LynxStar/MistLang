#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] pair = new int[2];
        pair[0] = 1;
        pair[1] = 2;
        int[] t3 = pair;
        if (((t3.Length == 2) && ((t3[0] > 0) && (t3[1] > 0))))
        {
            Console.WriteLine("Array has two positive elements");
        }
        int[] triple = new int[3];
        triple[0] = 10;
        triple[1] = 20;
        triple[2] = 30;
        int[] t15 = triple;
        if (((t15.Length >= 1) && (t15[0] > 0)))
        {
            Console.WriteLine("Array starts with a positive number");
        }
    }
}

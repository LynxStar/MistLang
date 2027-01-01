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
        int[] empty = numbers[new System.Range(new System.Index(0, false), new System.Index(0, false))];
        if ((empty.Length == 0))
        {
            Console.WriteLine("empty matched");
        }
        if ((numbers.Length == 0))
        {
            Console.WriteLine("unreachable");
        }
        else
        {
            Console.WriteLine("numbers is not empty");
        }
    }
}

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
        if (((t2.Length >= 1) && (t2[0] == 10)))
        {
            Console.WriteLine("starts with 10");
        }
        int[] t8 = numbers;
        bool t11;
        if ((t8.Length >= 1))
        {
            System.Index t12 = new System.Index(1, true);
            t11 = (t8[t12] == 50);
        }
        else
        {
            t11 = false;
        }
        if (t11)
        {
            Console.WriteLine("ends with 50");
        }
    }
}

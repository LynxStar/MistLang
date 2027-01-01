#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] t1 = new int[3];
        t1[0] = 1;
        t1[1] = 2;
        t1[2] = 3;
        int[] triple = t1;
        int[] t2 = triple;
        if (((t2.Length == 3) && ((t2[0] == 1) && ((t2[1] == 2) && (t2[2] == 3)))))
        {
            Console.WriteLine("matched exactly [1, 2, 3]");
        }
        int[] t14 = new int[2];
        t14[0] = 1;
        t14[1] = 2;
        int[] pair = t14;
        int[] t15 = pair;
        if (((t15.Length == 3) && ((t15[0] == 1) && ((t15[1] == 2) && (t15[2] == 3)))))
        {
            Console.WriteLine("unreachable");
        }
        else
        {
            Console.WriteLine("length mismatch: no match");
        }
    }
}

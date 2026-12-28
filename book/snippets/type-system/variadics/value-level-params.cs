#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int SumAll(params int[] xs)
    {
        int total = 0;
        {
            int[] t1 = xs;
            int t2 = t1.Length;
            int index = 0;
            while ((index < t2))
            {
                int x = t1[index];
                total = (total + x);
                index = (index + 1);
            }
        }
        return total;
    }
    public static void Main(string[] cmdArgs)
    {
        int[] t1 = new int[4];
        t1[0] = 1;
        t1[1] = 2;
        t1[2] = 3;
        t1[3] = 4;
        int sum = Program.SumAll(t1);
        Console.WriteLine(("sum=" + MistText.Format(sum)));
    }
}

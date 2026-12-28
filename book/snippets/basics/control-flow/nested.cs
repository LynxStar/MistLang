#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int[] values = new int[5];
        values[0] = 3;
        values[1] = 7;
        values[2] = 2;
        values[3] = 9;
        values[4] = 4;
        int sum = 0;
        {
            int[] t6 = values;
            int t7 = t6.Length;
            int index = 0;
            while ((index < t7))
            {
                int v = t6[index];
                if ((v > 5))
                {
                    sum = (sum + v);
                }
                index = (index + 1);
            }
        }
        Console.WriteLine(("Sum of values > 5: " + MistText.Format(sum)));
    }
}

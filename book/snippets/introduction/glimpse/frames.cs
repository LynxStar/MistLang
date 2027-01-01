#nullable enable annotations
using Console = System.Console;
namespace Audio;
public class Program
{
    public static void Copy(int[] input, int[] output)
    {
        int i = 0;
        while (true)
        {
            int t2 = 2;
            if ((i < t2))
            {
            }
            else
            {
                break;
            }
            {
                int[] t4 = output;
                int t5 = i;
                int t8 = input[i];
                t4[t5] = t8;
            }
            i = (i + 1);
        }
    }
    public static void Copy(int[] input, int[] output, int N)
    {
        int i = 0;
        while ((i < N))
        {
            {
                int[] t4 = output;
                int t5 = i;
                int t8 = input[i];
                t4[t5] = t8;
            }
            i = (i + 1);
        }
    }
    public static void Process(int count)
    {
        if (((count < 1) || (count > 64)))
        {
            return;
        }
        int t6 = count;
        int[] source = new int[count];
        int[] target = new int[count];
        source[(count - 1)] = 42;
        int[] t11 = source;
        int t10 = t11.Length;
        Program.Copy(t11, target, t10);
        Console.WriteLine(MistText.Format(((object)target[(count - 1)])));
    }
    public static void Main()
    {
        int[] t1 = new int[2];
        t1[0] = 12;
        t1[1] = 34;
        int[] left = t1;
        int[] right = new int[2];
        Program.Copy(left, right);
        Console.WriteLine(MistText.Format(((object)right[1])));
        Program.Process(8);
        Program.Process(0);
    }
}

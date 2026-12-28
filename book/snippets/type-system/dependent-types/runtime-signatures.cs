#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int[] Zeroes(int N)
    {
        System.Func<int, int> t1 = (int k) =>
        {
            return 0;
        };
        int[] t2 = new int[N];
        int index = 0;
        while ((index < N))
        {
            int t4 = t1(index);
            t2[index] = t4;
            index = (index + 1);
        }
        return t2;
    }
    public static void Blit(int[] source, int[] target, int N)
    {
        int i = 0;
        while ((i < N))
        {
            {
                int[] t4 = target;
                int t5 = i;
                int t8 = source[i];
                t4[t5] = t8;
            }
            i = (i + 1);
        }
    }
    public static int[] Ones(int n)
    {
        int t1 = n;
        System.Func<int, int> t2 = (int k) =>
        {
            return 1;
        };
        int[] t3 = new int[t1];
        int index = 0;
        while ((index < t1))
        {
            int t5 = t2(index);
            t3[index] = t5;
            index = (index + 1);
        }
        return t3;
    }
    public static void Signatures(int count)
    {
        int t2 = count;
        int t1 = t2;
        int[] a = Program.Ones(t2);
        int[] b = Program.Zeroes(count);
        int[] t5 = a;
        int t4 = t5.Length;
        Program.Blit(t5, b, t4);
        Console.WriteLine(("b: length " + MistText.Format(b.Length)));
        if ((count > 0))
        {
            Console.WriteLine(("b[0] after the copy: " + MistText.Format(b[0])));
        }
    }
    public static void Main()
    {
        int t1 = ((int)3);
        Program.Signatures(t1);
        int t2 = ((int)0);
        Program.Signatures(t2);
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Sizes(int n)
    {
        int[] a = new int[n];
        int[] t1 = a;
        int t3 = (n - 1);
        int t4 = n;
        t1[t3] = t4;
        string t6 = MistText.Format(a.Length);
        string t11 = MistText.Format(a[(n - 1)]);
        Console.WriteLine(((("a: length " + t6) + ", last ") + t11));
        if ((n > 20))
        {
            int[] b = new int[n];
            Console.WriteLine(("b: length " + MistText.Format(b.Length)));
        }
        int seven = 7;
        int[] c = new int[seven];
        int[] d = c;
        Console.WriteLine(("d: length " + MistText.Format(d.Length)));
    }
    public static void Plain(int k)
    {
        if ((k >= 0))
        {
            int[] e = new int[k];
            Console.WriteLine(("e: length " + MistText.Format(e.Length)));
        }
    }
    public static void Main()
    {
        int t1 = ((int)15);
        Program.Sizes(t1);
        int t2 = ((int)25);
        Program.Sizes(t2);
        Program.Plain(4);
    }
}

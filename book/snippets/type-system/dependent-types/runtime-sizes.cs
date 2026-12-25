using Standard;

namespace Snippet;

public class Program
{
    public static void Sizes(int n)
    {
        int[] a = new int[n];
        a[n - 1] = n;
        System.Console.WriteLine(System.FormattableString.Invariant($"a: length {a.Length}, last {a[n - 1]}"));
        if (n > 20)
        {
            int[] b = new int[n];
            System.Console.WriteLine(System.FormattableString.Invariant($"b: length {b.Length}"));
        }
        int seven = 7;
        int[] c = new int[seven];
        int[] d = c;
        System.Console.WriteLine(System.FormattableString.Invariant($"d: length {d.Length}"));
    }

    public static void Plain(int k)
    {
        if (k >= 0)
        {
            int[] e = new int[k];
            System.Console.WriteLine(System.FormattableString.Invariant($"e: length {e.Length}"));
        }
    }

    public static void Main()
    {
        Sizes(15);
        Sizes(25);
        Plain(4);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

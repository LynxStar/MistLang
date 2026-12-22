using Standard;

namespace Snippet;

public class Program
{
    public static int[] Zeroes(int __N)
    {
        return MistArray.Generate<int>(__N, (int k) => 0);
    }

    public static void Blit(int __N, int[] source, int[] target)
    {
        for (int i = 0; i < __N; i++)
        {
            target[i] = source[i];
        }
    }

    public static int[] Ones(int n)
    {
        return MistArray.Generate<int>(n, (int k) => 1);
    }

    public static void Signatures(int count)
    {
        int[] a = Ones(count);
        int[] b = Zeroes(count);
        Blit(a.Length, a, b);
        System.Console.WriteLine(System.FormattableString.Invariant($"b: length {b.Length}"));
        if (count > 0)
        {
            System.Console.WriteLine(System.FormattableString.Invariant($"b[0] after the copy: {b[0]}"));
        }
    }

    public static void Main()
    {
        Signatures(3);
        Signatures(0);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

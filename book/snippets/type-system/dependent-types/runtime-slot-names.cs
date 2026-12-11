using Standard;

namespace Snippet;

public class Program
{
    public static void Written(int n, string[] source)
    {
        int size = n + 1;
        string[] a = MistArray.Generate<string>(size, (int k) => "x");
        System.Console.WriteLine(System.FormattableString.Invariant($"a: length {a.Length}"));
        _ = source.Length;
        string[] b = MistArray.Generate<string>(source.Length, (int k) => "y");
        System.Console.WriteLine(System.FormattableString.Invariant($"b: length {b.Length}"));
    }

    public static void Main()
    {
        Written(15, new string[] { "p", "q" });
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

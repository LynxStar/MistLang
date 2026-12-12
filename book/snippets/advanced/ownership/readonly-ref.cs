using global::Standard;

namespace Snippet;

public class ReadonlyRefDemo
{
    public static void ReadPair(ref readonly global::Snippet.Pair p)
    {
        int sum = p.X + p.Y;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"readonly ref sum={sum}"));
    }

    public static void Run()
    {
        global::Snippet.Pair p = new global::Snippet.Pair(3, 7);
        ReadPair(in p);
        p.SetX(100);
        global::System.Console.WriteLine($"after readonly ref={p.Describe()}");
    }

    public ReadonlyRefDemo()
    {
    }

    public static ReadonlyRefDemo __CreateDefault()
    {
        return new ReadonlyRefDemo();
    }
}

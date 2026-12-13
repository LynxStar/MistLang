using global::Standard;

namespace Snippet;

public class BorrowedDemo
{
    public static void MutatePair(global::Snippet.Pair p)
    {
        p.SetX(999);
        global::System.Console.WriteLine($"borrowed mutated={p.Describe()}");
    }

    public static void Run()
    {
        global::Snippet.Pair p = new global::Snippet.Pair(1, 2);
        MutatePair(p);
        global::System.Console.WriteLine($"owner after return={p.Describe()}");
    }

    public BorrowedDemo()
    {
    }

    public static BorrowedDemo __CreateDefault()
    {
        return new BorrowedDemo();
    }
}

using global::Standard;

namespace Snippet;

public class FrozenDemo
{
    public static void FreezeAndRead(global::Snippet.Pair p)
    {
        int sum = p.X + p.Y;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"frozen sum={sum}"));
    }

    public static void Run()
    {
        global::Snippet.Pair p = new global::Snippet.Pair(5, 10);
        FreezeAndRead(p);
        p.SetX(50);
        global::System.Console.WriteLine($"after thaw={p.Describe()}");
    }

    public FrozenDemo()
    {
    }

    public static FrozenDemo __CreateDefault()
    {
        return new FrozenDemo();
    }
}

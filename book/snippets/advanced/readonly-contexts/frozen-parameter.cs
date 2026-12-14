using global::Standard;

namespace Snippet;

public class Pair
{
    public int X;
    public int Y;

    public Pair(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    public int Sum()
    {
        return this.X + this.Y;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Pair({this.X}, {this.Y})");
    }

    public void SetX(int x)
    {
        this.X = x;
    }
}

public class FrozenDemo
{
    public static void FreezeAndRead(global::Snippet.Pair p)
    {
        int sum = p.Sum();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"frozen sum={sum}"));
    }

    public static void Main(string[] args)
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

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

    public void SetX(int x)
    {
        this.X = x;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Pair({this.X}, {this.Y})");
    }
}

public class OwnedDemo
{
    public static void Run()
    {
        global::Snippet.Pair p = new global::Snippet.Pair(3, 7);
        p.SetX(100);
        global::System.Console.WriteLine($"owned pair={p.Describe()}");
    }

    public OwnedDemo()
    {
    }

    public static OwnedDemo __CreateDefault()
    {
        return new OwnedDemo();
    }
}

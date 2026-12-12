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

public class Program
{
    public static void MutateBorrowed(global::Snippet.Pair p)
    {
        p.SetX(999);
        global::System.Console.WriteLine($"mutated={p.Describe()}");
    }

    public static void Main()
    {
        global::Snippet.Pair p = new global::Snippet.Pair(1, 2);
        MutateBorrowed(p);
        global::System.Console.WriteLine($"owner after={p.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

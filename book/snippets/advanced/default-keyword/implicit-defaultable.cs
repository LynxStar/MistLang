using global::Standard;

namespace Snippet;

public class Point
{
    public int X;
    public int Y;

    public Point()
    {
        this.X = default(int);
        this.Y = default(int);
    }

    public static Point __CreateDefault()
    {
        return new Point();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Point p1 = new global::Snippet.Point();
        global::Snippet.Point p2 = global::Snippet.Point.__CreateDefault();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"new: X={p1.X} Y={p1.Y}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"default: X={p2.X} Y={p2.Y}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

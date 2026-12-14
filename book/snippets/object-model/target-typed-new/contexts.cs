using global::Standard;

namespace Snippet;

internal class Point
{
    public int X;
    public int Y;

    public Point(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Point({this.X}, {this.Y})");
    }
}

internal class Container
{
    public global::Snippet.Point Origin = new global::Snippet.Point(0, 0);

    public Container()
    {
    }

    public static Container __CreateDefault()
    {
        return new Container();
    }
}

internal class Program
{
    public static global::Snippet.Point MakePoint(int x, int y)
    {
        return new global::Snippet.Point(x, y);
    }

    public static void PrintPoint(global::Snippet.Point p)
    {
        global::System.Console.WriteLine(p.Describe());
    }

    public static void Main(string[] args)
    {
        global::Snippet.Point p1 = new global::Snippet.Point(1, 2);
        global::Snippet.Point p2 = new global::Snippet.Point(0, 0);
        p2 = new global::Snippet.Point(3, 4);
        global::Snippet.Point p3 = MakePoint(5, 6);
        PrintPoint(new global::Snippet.Point(7, 8));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

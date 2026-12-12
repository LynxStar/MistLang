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

internal class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Point p = new global::Snippet.Point(3, 4);
        global::System.Console.WriteLine(p.Describe());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

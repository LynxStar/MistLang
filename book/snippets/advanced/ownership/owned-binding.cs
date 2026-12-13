using global::Standard;

namespace Snippet;

public class Point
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

public class OwnedBindingDemo
{
    public static void Main()
    {
        global::Snippet.Point p = new global::Snippet.Point(3, 7);
        global::System.Console.WriteLine($"owned binding={p.Describe()}");
    }

    public OwnedBindingDemo()
    {
    }

    public static OwnedBindingDemo __CreateDefault()
    {
        return new OwnedBindingDemo();
    }
}

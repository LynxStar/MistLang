using global::Standard;

namespace Snippet;

public class Point
{
    private int x;
    private int y;

    public Point(int x, int y)
    {
        this.x = default(int);
        this.y = default(int);
        this.x = x;
        this.y = y;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Point({this.x}, {this.y})");
    }

    public global::Snippet.Point Translate(int dx, int dy)
    {
        return new global::Snippet.Point(this.x + dx, this.y + dy);
    }

    public static void Main(string[] args)
    {
        global::Snippet.Point p = new global::Snippet.Point(3, 4);
        global::System.Console.WriteLine(p.Describe());
        global::Snippet.Point moved = p.Translate(10, 20);
        global::System.Console.WriteLine(moved.Describe());
    }
}

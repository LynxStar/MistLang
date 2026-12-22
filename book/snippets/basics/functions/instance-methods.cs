using Standard;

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
        return System.FormattableString.Invariant($"Point({this.x}, {this.y})");
    }

    public Point Translate(int dx, int dy)
    {
        return new Point(this.x + dx, this.y + dy);
    }

    public static void Main(string[] args)
    {
        Point p = new Point(3, 4);
        System.Console.WriteLine(p.Describe());
        Point moved = p.Translate(10, 20);
        System.Console.WriteLine(moved.Describe());
    }
}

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

    public int DistanceFromOrigin()
    {
        return global::System.Math.Abs(this.x) + global::System.Math.Abs(this.y);
    }

    public static void Main(string[] args)
    {
        global::Snippet.Point p = new global::Snippet.Point(3, 4);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Distance: {p.DistanceFromOrigin()}"));
    }
}

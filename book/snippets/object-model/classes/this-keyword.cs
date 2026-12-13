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

    public global::Snippet.Point Translate(int dx, int dy)
    {
        return new global::Snippet.Point(this.x + dx, this.y + dy);
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Point({this.x}, {this.y})");
    }
}

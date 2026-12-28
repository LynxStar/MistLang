#nullable enable annotations
namespace Snippet;
public class Point
{
    private int x;
    private int y;
    public Point(int x, int y)
    {
        this.x = x;
        this.y = y;
    }
    public Point Translate(int dx, int dy)
    {
        return new Point((this.x + dx), (this.y + dy));
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.x);
        string t4 = MistText.Format(this.y);
        return (((("Point(" + t2) + ", ") + t4) + ")");
    }
}

#nullable enable annotations
using Console = System.Console;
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
    public string Describe()
    {
        string t2 = MistText.Format(this.x);
        string t4 = MistText.Format(this.y);
        return (((("Point(" + t2) + ", ") + t4) + ")");
    }
    public Point Translate(int dx, int dy)
    {
        return new Point((this.x + dx), (this.y + dy));
    }
    public static void Main(string[] args)
    {
        Point p = new Point(3, 4);
        Console.WriteLine(p.Describe());
        Point moved = p.Translate(10, 20);
        Console.WriteLine(moved.Describe());
    }
}

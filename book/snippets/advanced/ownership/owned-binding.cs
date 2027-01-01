#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class OwnedBindingDemo
{
    public static void Main()
    {
        Point p = new Point(3, 7);
        Console.WriteLine(("owned binding=" + p.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public class Point
{
    public int X;
    public int Y;
    public Point(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("Point(" + t2) + ", ") + t4) + ")");
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static Point MakePoint(int x, int y)
    {
        return new Point(x, y);
    }
    public static void PrintPoint(Point p)
    {
        Console.WriteLine(p.Describe());
    }
    public static void Main(string[] args)
    {
        Point p1 = new Point(1, 2);
        Point p2 = new Point(0, 0);
        p2 = new Point(3, 4);
        Point p3 = Program.MakePoint(5, 6);
        Program.PrintPoint(new Point(7, 8));
    }
}

#nullable enable annotations
namespace Snippet;
internal class Point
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

#nullable enable annotations
namespace Snippet;
internal class Container
{
    public Point Origin = Container.Initialize_Origin();
    internal static Point Initialize_Origin()
    {
        return new Point(0, 0);
    }
}

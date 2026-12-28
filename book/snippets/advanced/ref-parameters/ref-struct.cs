#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    private static void MutatePoint(ref Point p)
    {
        p.X = 100;
        p.Y = 200;
    }
    public static void Main()
    {
        Point pt = new Point(1, 2);
        Console.WriteLine(("before: " + pt.Describe()));
        Program.MutatePoint(ref pt);
        Console.WriteLine(("after: " + pt.Describe()));
    }
}

#nullable enable annotations
namespace Snippet;
public struct Point
{
    public int X;
    public int Y;
    public Point(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    public readonly string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("Point(" + t2) + ", ") + t4) + ")");
    }
}

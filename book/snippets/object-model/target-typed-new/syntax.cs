#nullable enable annotations
using Console = System.Console;
namespace Snippet;
internal class Program
{
    public static void Main(string[] args)
    {
        Point p = new Point(3, 4);
        Console.WriteLine(p.Describe());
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

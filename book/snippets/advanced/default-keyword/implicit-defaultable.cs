#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Point p1 = new Point();
        Point p2 = new Point();
        string t2 = MistText.Format(p1.X);
        string t4 = MistText.Format(p1.Y);
        Console.WriteLine(((("new: X=" + t2) + " Y=") + t4));
        string t9 = MistText.Format(p2.X);
        string t11 = MistText.Format(p2.Y);
        Console.WriteLine(((("default: X=" + t9) + " Y=") + t11));
    }
}

#nullable enable annotations
namespace Snippet;
public class Point
{
    public int X;
    public int Y;
}

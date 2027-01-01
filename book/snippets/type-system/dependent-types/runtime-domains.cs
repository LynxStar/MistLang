#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Combine(Marker_Of_Runtime_Snippet_Point a, Marker_Of_Runtime_Snippet_Point b, Point P)
    {
        return (a.Sum() + b.Sum());
    }
    public static void Domains(Point p, Point q, Point r)
    {
        Marker_Of_Runtime_Snippet_Point m = new Marker_Of_Runtime_Snippet_Point(p);
        string t4 = MistText.Format(m.Sum());
        Point t5 = m.__value_Snippet_Marker___P;
        string t7 = MistText.Format(t5.X);
        Console.WriteLine(((("m.Sum() = " + t4) + ", m.P.X = ") + t7));
        Marker_Of_Runtime_Snippet_Point n = new Marker_Of_Runtime_Snippet_Point(p);
        Marker_Of_Runtime_Snippet_Point t13 = m;
        Point t12 = t13.__value_Snippet_Marker___P;
        Console.WriteLine(("Combine(m, n) = " + MistText.Format(Program.Combine(t13, n, t12))));
        Point t18 = p;
        Marker_Of_Runtime_Snippet_Point other = new Marker_Of_Runtime_Snippet_Point(r);
        Console.WriteLine(("other.Sum() = " + MistText.Format(other.Sum())));
        PointCounter_Of_Runtime_Snippet_Point__Storage.ForClosing(p).value_hits = 5;
        Console.WriteLine(("PointCounter<q>.hits = " + MistText.Format(PointCounter_Of_Runtime_Snippet_Point__Storage.ForClosing(q).value_hits)));
        Console.WriteLine(("PointCounter<r>.hits = " + MistText.Format(PointCounter_Of_Runtime_Snippet_Point__Storage.ForClosing(r).value_hits)));
    }
    public static void Main()
    {
        Program.Domains(new Point(1, 2), new Point(1, 2), new Point(3, 4));
    }
}

#nullable enable annotations
namespace Snippet;
public readonly struct Point
{
    public readonly int X;
    public readonly int Y;
    public Point(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
}

#nullable enable annotations
namespace Snippet;
public class Marker_Of_Runtime_Snippet_Point
{
    internal Point __value_Snippet_Marker___P;
    public int Sum()
    {
        Point t1 = this.__value_Snippet_Marker___P;
        int t2 = t1.X;
        Point t3 = this.__value_Snippet_Marker___P;
        return (t2 + t3.Y);
    }
    public Marker_Of_Runtime_Snippet_Point(Point P)
    {
        this.__value_Snippet_Marker___P = P;
    }
}

#nullable enable annotations
namespace Snippet;
public class PointCounter_Of_Runtime_Snippet_Point
{
    internal Point __value_Snippet_PointCounter___P;
}

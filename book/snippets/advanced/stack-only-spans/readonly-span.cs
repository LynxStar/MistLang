#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        System.ReadOnlySpan<int> t1 = stackalloc int[3];
        System.ReadOnlySpan<int> ro = t1;
        Console.WriteLine(("ro.Length=" + MistText.Format(ro.Length)));
        System.ReadOnlySpan<int> t5 = ro;
        Console.WriteLine(("ro[0]=" + MistText.Format(t5[0])));
        System.Span<Snippet.Point> t9 = stackalloc Snippet.Point[2];
        System.Span<Snippet.Point> points = t9;
        System.Span<Snippet.Point> t10 = points;
        Snippet.Point t11 = new Snippet.Point(1, 2);
        t10[0] = t11;
        System.Span<Snippet.Point> t12 = points;
        Snippet.Point t13 = new Snippet.Point(3, 4);
        t12[1] = t13;
        System.Span<Snippet.Point> t14 = points;
        Console.WriteLine(("points[0].x=" + MistText.Format(t14[0].x)));
        System.Span<Snippet.Point> t18 = points;
        Console.WriteLine(("points[1].y=" + MistText.Format(t18[1].y)));
        return 0;
    }
}

#nullable enable annotations
namespace Snippet;
public struct Point
{
    public int x;
    public int y;
    public Point(int a, int b)
    {
        this.x = a;
        this.y = b;
    }
}

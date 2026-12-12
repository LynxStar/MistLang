using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Point
{
    public int X;
    public int Y;

    public Point(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    private Point(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly string Describe()
    {
        return global::System.FormattableString.Invariant($"Point({this.X}, {this.Y})");
    }
}

public class Program
{
    private static void MutatePoint(ref global::Snippet.Point p)
    {
        p.X = 100;
        p.Y = 200;
    }

    public static void Main()
    {
        global::Snippet.Point pt = new global::Snippet.Point(1, 2);
        global::System.Console.WriteLine($"before: {pt.Describe()}");
        MutatePoint(ref pt);
        global::System.Console.WriteLine($"after: {pt.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

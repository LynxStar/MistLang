using global::Standard;

namespace StampableGuarantee;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Point
{
    public int X;
    public int Y;

    private Point(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public Point()
    {
        this.X = default(int);
        this.Y = default(int);
    }

    public static Point __CreateDefault()
    {
        return new Point();
    }
}

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Box<T>
    where T : unmanaged
{
    public T Item;

    public Box(T item)
    {
        this.Item = default(Box<T>).Item!;
        this.Item = item;
    }

    private Box(T p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Item = p0;
    }

    internal static Box<T> __FromParts(T p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Box<T>(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::StampableGuarantee.Point[] points = new global::StampableGuarantee.Point[2];
        global::StampableGuarantee.Box<global::StampableGuarantee.Point>[] boxes = new global::StampableGuarantee.Box<global::StampableGuarantee.Point>[2];
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"points[0].X={points[0].X}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"boxes[0].Item.Y={boxes[0].Item.Y}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

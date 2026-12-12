using global::Standard;

namespace StampableConstraint;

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

public class Program
{
    private static int AllocationLength<T>()
        where T : unmanaged
    {
        T[] items = global::MistStamp.Array(new T[2]);
        global::System.Span<T> buffer = global::MistStamp.Span(stackalloc T[3]);
        return items.Length + buffer.Length;
    }

    private static int Forward<T>()
        where T : unmanaged
    {
        return AllocationLength<T>();
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"int length={Forward<int>()}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"point length={(Forward<global::StampableConstraint.Point>())}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

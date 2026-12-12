using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Vec2
{
    public int X;
    public int Y;

    public Vec2(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    private Vec2(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Vec2 __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Vec2(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly string Describe()
    {
        return global::System.FormattableString.Invariant($"Vec2({this.X}, {this.Y})");
    }
}

public class ValueTypeDemo
{
    public static void AcceptReadonly(ref readonly global::Snippet.Vec2 v)
    {
        global::System.Console.WriteLine($"readonly ref vec={v.Describe()}");
    }

    public static void AcceptFrozen(global::Snippet.Vec2 v)
    {
        global::System.Console.WriteLine($"frozen vec={v.Describe()}");
    }

    public static void AcceptBorrowed(scoped ref global::Snippet.Vec2 v)
    {
        global::System.Console.WriteLine($"borrowed vec={v.Describe()}");
    }

    public static void AcceptOwned(global::Snippet.Vec2 v)
    {
        global::System.Console.WriteLine($"owned vec={v.Describe()}");
    }

    public static void Main()
    {
        global::Snippet.Vec2 v = new global::Snippet.Vec2(3, 4);
        AcceptReadonly(in v);
        AcceptFrozen(v);
        AcceptBorrowed(ref v);
        AcceptOwned(v);
        global::System.Console.WriteLine($"original after all passes={v.Describe()}");
    }

    public ValueTypeDemo()
    {
    }

    public static ValueTypeDemo __CreateDefault()
    {
        return new ValueTypeDemo();
    }
}

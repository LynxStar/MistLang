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

    public static global::Snippet.Vec2 operator +(global::Snippet.Vec2 a, global::Snippet.Vec2 b)
    {
        return new global::Snippet.Vec2(a.X + b.X, a.Y + b.Y);
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Vec2 position = new global::Snippet.Vec2(1, 2);
        position += new global::Snippet.Vec2(10, 20);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"position is {position.X}, {position.Y}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

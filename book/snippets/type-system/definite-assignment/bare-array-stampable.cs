using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Vector2
{
    public int X;
    public int Y;

    private Vector2(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Vector2 __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Vector2(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public Vector2()
    {
        this.X = default(int);
        this.Y = default(int);
    }

    public static Vector2 __CreateDefault()
    {
        return new Vector2();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        int[] counts = new int[4];
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"counts[0]={counts[0]}"));
        global::Snippet.Vector2[] positions = new global::Snippet.Vector2[3];
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"positions[0].X={positions[0].X}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"positions[1].Y={positions[1].Y}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

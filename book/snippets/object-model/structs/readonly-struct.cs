using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct Vector2
{
    public readonly int X;
    public readonly int Y;

    public Vector2(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    private Vector2(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Vector2 __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Vector2(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public int MagnitudeSquared()
    {
        return this.X * this.X + this.Y * this.Y;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Vector2(X={this.X}, Y={this.Y})");
    }
}

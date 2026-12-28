#nullable enable annotations
namespace Snippet;
public readonly struct Vector2
{
    public readonly int X;
    public readonly int Y;
    public Vector2(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    public int MagnitudeSquared()
    {
        return ((this.X * this.X) + (this.Y * this.Y));
    }
    public string Describe()
    {
        string t2 = MistText.Format(this.X);
        string t4 = MistText.Format(this.Y);
        return (((("Vector2(X=" + t2) + ", Y=") + t4) + ")");
    }
}

#nullable enable annotations
namespace Snippet;
public struct Point
{
    public int X;
    public int Y;
    public Point(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    internal Point(System.ValueTuple arg0, int arg1, int arg2)
    {
        this.X = arg1;
        this.Y = arg2;
    }
}

#nullable enable annotations
namespace Snippet;
public struct Point3D
{
    public int X;
    public int Y;
    public int Z;
    public Point3D(int x, int y, int z)
    {
        Point t3 = new Point(x, y);
        int t4 = t3.X;
        this.X = t4;
        int t5 = t3.Y;
        this.Y = t5;
        this.Z = z;
    }
    public static implicit operator Point(Point3D value)
    {
        return new Point(default(System.ValueTuple), value.X, value.Y);
    }
}

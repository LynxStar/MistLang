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
    public readonly Point Moved(int dx)
    {
        return new Point((this.X + dx), this.Y);
    }
    internal Point(System.ValueTuple arg0, int arg1, int arg2)
    {
        this.X = arg1;
        this.Y = arg2;
    }
}

#nullable enable annotations
namespace Snippet;
public readonly struct UserId
{
    public readonly int Value;
    public static implicit operator int(UserId value)
    {
        return value.Value;
    }
    public static explicit operator UserId(int value)
    {
        return new UserId(value);
    }
    internal UserId(int value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}

#nullable enable annotations
namespace Snippet;
public struct Position
{
    public int X;
    public int Y;
    public Position(int x, int y)
    {
        this.X = x;
        this.Y = y;
    }
    public readonly Position Moved(int dx)
    {
        return new Position((this.X + dx), this.Y);
    }
    public static implicit operator Point(Position value)
    {
        return new Point(default(System.ValueTuple), value.X, value.Y);
    }
    public static explicit operator Position(Point value)
    {
        return new Position(default(System.ValueTuple), value.X, value.Y);
    }
    internal Position(System.ValueTuple arg0, int arg1, int arg2)
    {
        this.X = arg1;
        this.Y = arg2;
    }
}

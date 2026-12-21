using Standard;

namespace Snippet;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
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

    private Point(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(Mist.Emission.CSharp.__StructInit));
    }

    public readonly Point Moved(int dx)
    {
        return new Point(this.X + dx, this.Y);
    }
}

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct UserId : IClonable<UserId>
{
    public readonly int Value;

    public UserId(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private UserId(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static UserId __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new UserId(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public UserId Clone()
        => new UserId(Value);

    public bool IsEven()
    {
        return this % 2 == 0;
    }

    public static implicit operator long(UserId value)
        => (long)(value.Value);

    public static implicit operator float(UserId value)
        => (float)(value.Value);

    public static implicit operator double(UserId value)
        => (double)(value.Value);

    public static implicit operator decimal(UserId value)
        => (decimal)(value.Value);

    public static implicit operator int(UserId value)
        => value.Value;

    public static explicit operator UserId(int value)
        => new UserId(value);

    public static UserId operator +(UserId a, UserId b)
        => new UserId((a.Value + b.Value));

    public static UserId operator -(UserId a, UserId b)
        => new UserId((a.Value - b.Value));

    public static UserId operator *(UserId a, UserId b)
        => new UserId((a.Value * b.Value));

    public static ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError operator /(UserId a, UserId b)
    {
        var checkedResult = ResultArithmetic.DivideChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Success(new UserId(checkedResult.Value.AsInt32));
    }

    public static ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError operator %(UserId a, UserId b)
    {
        var checkedResult = ResultArithmetic.RemainderChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Snippet_UserId__Standard_DivisionError.Success(new UserId(checkedResult.Value.AsInt32));
    }

    public static bool operator <(UserId a, UserId b)
        => (a.Value < b.Value);

    public static bool operator >(UserId a, UserId b)
        => (a.Value > b.Value);

    public static bool operator <=(UserId a, UserId b)
        => (a.Value <= b.Value);

    public static bool operator >=(UserId a, UserId b)
        => (a.Value >= b.Value);

    public static bool operator ==(UserId a, UserId b)
        => (a.Value == b.Value);

    public static bool operator !=(UserId a, UserId b)
        => (a.Value != b.Value);

    public static UserId operator -(UserId a)
        => new UserId((-a.Value));
}
#pragma warning restore CS0660, CS0661

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Position
{
    public int X;
    public int Y;

    public Position(int x, int y)
    {
        this.X = default(int);
        this.Y = default(int);
        this.X = x;
        this.Y = y;
    }

    private Position(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Position __FromParts(int p0, int p1, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Position(p0, p1, default(Mist.Emission.CSharp.__StructInit));
    }

    public readonly Position Moved(int dx)
    {
        return new Position(this.X + dx, this.Y);
    }

    public static implicit operator Point(Position value)
    {
        var copy = default(Point);
        __Snippet_Point_X(ref copy) = __Snippet_Position_X(ref value);
        __Snippet_Point_Y(ref copy) = __Snippet_Position_Y(ref value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "X")]
    private static extern ref int __Snippet_Position_X(ref Position target);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Y")]
    private static extern ref int __Snippet_Position_Y(ref Position target);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "X")]
    private static extern ref int __Snippet_Point_X(ref Point target);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Y")]
    private static extern ref int __Snippet_Point_Y(ref Point target);

    public static explicit operator Position(Point value)
    {
        var copy = default(Position);
        __Snippet_Position_X(ref copy) = __Snippet_Point_X(ref value);
        __Snippet_Position_Y(ref copy) = __Snippet_Point_Y(ref value);
        return copy;
    }
}

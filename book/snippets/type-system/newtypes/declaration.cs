using global::Standard;

namespace Snippet;

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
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

    private Point(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Point __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Point(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly global::Snippet.Point Moved(int dx)
    {
        return new global::Snippet.Point(this.X + dx, this.Y);
    }
}

#pragma warning disable CS0660, CS0661
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public readonly struct UserId : global::Standard.IClonable<global::Snippet.UserId>
{
    public readonly int Value;

    public UserId(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    private UserId(int p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static UserId __FromParts(int p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new UserId(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public global::Snippet.UserId Clone()
        => new global::Snippet.UserId(Value);

    public bool IsEven()
    {
        return this % 2 == 0;
    }

    public static implicit operator long(global::Snippet.UserId value)
        => (long)(value.Value);

    public static implicit operator float(global::Snippet.UserId value)
        => (float)(value.Value);

    public static implicit operator double(global::Snippet.UserId value)
        => (double)(value.Value);

    public static implicit operator decimal(global::Snippet.UserId value)
        => (decimal)(value.Value);

    public static implicit operator int(global::Snippet.UserId value)
        => value.Value;

    public static explicit operator global::Snippet.UserId(int value)
        => new global::Snippet.UserId(value);

    public static global::Snippet.UserId operator +(global::Snippet.UserId a, global::Snippet.UserId b)
        => new global::Snippet.UserId((a.Value + b.Value));

    public static global::Snippet.UserId operator -(global::Snippet.UserId a, global::Snippet.UserId b)
        => new global::Snippet.UserId((a.Value - b.Value));

    public static global::Snippet.UserId operator *(global::Snippet.UserId a, global::Snippet.UserId b)
        => new global::Snippet.UserId((a.Value * b.Value));

    public static global::Standard.Result__Snippet_UserId__Standard_DivisionError operator /(global::Snippet.UserId a, global::Snippet.UserId b)
    {
        var inspected = global::Standard.ResultArithmetic.DivideChecked(a.Value, b.Value).Inspect();
        if (inspected.IsTuple_2_Boolean_DivisionError)
        {
            return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Success(new global::Snippet.UserId(inspected.AsTuple_2_Boolean_Int32.Item2));
    }

    public static global::Standard.Result__Snippet_UserId__Standard_DivisionError operator %(global::Snippet.UserId a, global::Snippet.UserId b)
    {
        var inspected = global::Standard.ResultArithmetic.RemainderChecked(a.Value, b.Value).Inspect();
        if (inspected.IsTuple_2_Boolean_DivisionError)
        {
            return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return global::Standard.Result__Snippet_UserId__Standard_DivisionError.Success(new global::Snippet.UserId(inspected.AsTuple_2_Boolean_Int32.Item2));
    }

    public static bool operator <(global::Snippet.UserId a, global::Snippet.UserId b)
        => (a.Value < b.Value);

    public static bool operator >(global::Snippet.UserId a, global::Snippet.UserId b)
        => (a.Value > b.Value);

    public static bool operator <=(global::Snippet.UserId a, global::Snippet.UserId b)
        => (a.Value <= b.Value);

    public static bool operator >=(global::Snippet.UserId a, global::Snippet.UserId b)
        => (a.Value >= b.Value);

    public static bool operator ==(global::Snippet.UserId a, global::Snippet.UserId b)
        => (a.Value == b.Value);

    public static bool operator !=(global::Snippet.UserId a, global::Snippet.UserId b)
        => (a.Value != b.Value);

    public static global::Snippet.UserId operator -(global::Snippet.UserId a)
        => new global::Snippet.UserId((-a.Value));
}
#pragma warning restore CS0660, CS0661

[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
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

    private Position(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.X = p0;
        this.Y = p1;
    }

    internal static Position __FromParts(int p0, int p1, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Position(p0, p1, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public readonly global::Snippet.Position Moved(int dx)
    {
        return new global::Snippet.Position(this.X + dx, this.Y);
    }

    public static implicit operator global::Snippet.Point(global::Snippet.Position value)
    {
        var copy = default(global::Snippet.Point);
        __Snippet_Point_X(ref copy) = __Snippet_Position_X(ref value);
        __Snippet_Point_Y(ref copy) = __Snippet_Position_Y(ref value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "X")]
    private static extern ref int __Snippet_Position_X(ref global::Snippet.Position target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Y")]
    private static extern ref int __Snippet_Position_Y(ref global::Snippet.Position target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "X")]
    private static extern ref int __Snippet_Point_X(ref global::Snippet.Point target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Y")]
    private static extern ref int __Snippet_Point_Y(ref global::Snippet.Point target);

    public static explicit operator global::Snippet.Position(global::Snippet.Point value)
    {
        var copy = default(global::Snippet.Position);
        __Snippet_Position_X(ref copy) = __Snippet_Point_X(ref value);
        __Snippet_Position_Y(ref copy) = __Snippet_Point_Y(ref value);
        return copy;
    }
}

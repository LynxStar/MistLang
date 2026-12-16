using Standard;

namespace Snippet;

public class Money
{
    public Money(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }
}

internal class Cash
{
    public Cash(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator Money?(Cash? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Money)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Money));
        __Snippet_Money_Amount_BackingField(copy) = __Snippet_Cash_Amount_BackingField(value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Cash_Amount_BackingField(Cash target);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Money_Amount_BackingField(Money target);

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Cash?(Money? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Cash)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Cash));
        __Snippet_Cash_Amount_BackingField(copy) = __Snippet_Money_Amount_BackingField(value);
        return copy;
    }
}

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Meters : IClonable<Meters>
{
    public readonly double Value;

    public Meters(double value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Meters(double p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Meters __FromParts(double p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Meters(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public Meters Clone()
        => new Meters(Value);

    public static implicit operator double(Meters value)
        => value.Value;

    public static explicit operator Meters(double value)
        => new Meters(value);

    public static Meters operator +(Meters a, Meters b)
        => new Meters((a.Value + b.Value));

    public static Meters operator -(Meters a, Meters b)
        => new Meters((a.Value - b.Value));

    public static Meters operator *(Meters a, Meters b)
        => new Meters((a.Value * b.Value));

    public static Meters operator /(Meters a, Meters b)
        => new Meters((a.Value / b.Value));

    public static Meters operator %(Meters a, Meters b)
        => new Meters((a.Value % b.Value));

    public static bool operator <(Meters a, Meters b)
        => (a.Value < b.Value);

    public static bool operator >(Meters a, Meters b)
        => (a.Value > b.Value);

    public static bool operator <=(Meters a, Meters b)
        => (a.Value <= b.Value);

    public static bool operator >=(Meters a, Meters b)
        => (a.Value >= b.Value);

    public static bool operator ==(Meters a, Meters b)
        => (a.Value == b.Value);

    public static bool operator !=(Meters a, Meters b)
        => (a.Value != b.Value);

    public static Meters operator -(Meters a)
        => new Meters((-a.Value));
}
#pragma warning restore CS0660, CS0661

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Feet : IClonable<Feet>
{
    public readonly double Value;

    public Feet(double value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Feet(double p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Feet __FromParts(double p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Feet(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public Feet Clone()
        => new Feet(Value);

    public static implicit operator double(Feet value)
        => value.Value;

    public static explicit operator Feet(double value)
        => new Feet(value);

    public static Feet operator +(Feet a, Feet b)
        => new Feet((a.Value + b.Value));

    public static Feet operator -(Feet a, Feet b)
        => new Feet((a.Value - b.Value));

    public static Feet operator *(Feet a, Feet b)
        => new Feet((a.Value * b.Value));

    public static Feet operator /(Feet a, Feet b)
        => new Feet((a.Value / b.Value));

    public static Feet operator %(Feet a, Feet b)
        => new Feet((a.Value % b.Value));

    public static bool operator <(Feet a, Feet b)
        => (a.Value < b.Value);

    public static bool operator >(Feet a, Feet b)
        => (a.Value > b.Value);

    public static bool operator <=(Feet a, Feet b)
        => (a.Value <= b.Value);

    public static bool operator >=(Feet a, Feet b)
        => (a.Value >= b.Value);

    public static bool operator ==(Feet a, Feet b)
        => (a.Value == b.Value);

    public static bool operator !=(Feet a, Feet b)
        => (a.Value != b.Value);

    public static Feet operator -(Feet a)
        => new Feet((-a.Value));
}
#pragma warning restore CS0660, CS0661

public class Program
{
    public static void Main(string[] args)
    {
        Position position = new Position(1, 2);
        Point point = position;
        point.X = 99;
        Position entered = ((Position)(point));
        Position moved = entered.Moved(5);
        Money money = new Cash(7);
        Cash cash = ((Cash)(money));
        Feet feet = ((Feet)(3.5));
        Meters meters = ((Meters)((double)(feet)));
        System.Console.WriteLine(System.FormattableString.Invariant($"position.X={position.X} point.X={point.X} moved.X={moved.X}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"money={money.Amount} cash={cash.Amount} meters={meters}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

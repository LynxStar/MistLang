using global::Standard;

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

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator global::Snippet.Money?(global::Snippet.Cash? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Money)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Money));
        __Snippet_Money_Amount_BackingField(copy) = __Snippet_Cash_Amount_BackingField(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Cash_Amount_BackingField(global::Snippet.Cash target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Money_Amount_BackingField(global::Snippet.Money target);

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Cash?(global::Snippet.Money? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Cash)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Cash));
        __Snippet_Cash_Amount_BackingField(copy) = __Snippet_Money_Amount_BackingField(value);
        return copy;
    }
}

#pragma warning disable CS0660, CS0661
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Meters : global::Standard.IClonable<global::Snippet.Meters>
{
    public readonly double Value;

    public Meters(double value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    private Meters(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Meters __FromParts(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Meters(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public global::Snippet.Meters Clone()
        => new global::Snippet.Meters(Value);

    public static implicit operator double(global::Snippet.Meters value)
        => value.Value;

    public static explicit operator global::Snippet.Meters(double value)
        => new global::Snippet.Meters(value);

    public static global::Snippet.Meters operator +(global::Snippet.Meters a, global::Snippet.Meters b)
        => new global::Snippet.Meters((a.Value + b.Value));

    public static global::Snippet.Meters operator -(global::Snippet.Meters a, global::Snippet.Meters b)
        => new global::Snippet.Meters((a.Value - b.Value));

    public static global::Snippet.Meters operator *(global::Snippet.Meters a, global::Snippet.Meters b)
        => new global::Snippet.Meters((a.Value * b.Value));

    public static global::Snippet.Meters operator /(global::Snippet.Meters a, global::Snippet.Meters b)
        => new global::Snippet.Meters((a.Value / b.Value));

    public static global::Snippet.Meters operator %(global::Snippet.Meters a, global::Snippet.Meters b)
        => new global::Snippet.Meters((a.Value % b.Value));

    public static bool operator <(global::Snippet.Meters a, global::Snippet.Meters b)
        => (a.Value < b.Value);

    public static bool operator >(global::Snippet.Meters a, global::Snippet.Meters b)
        => (a.Value > b.Value);

    public static bool operator <=(global::Snippet.Meters a, global::Snippet.Meters b)
        => (a.Value <= b.Value);

    public static bool operator >=(global::Snippet.Meters a, global::Snippet.Meters b)
        => (a.Value >= b.Value);

    public static bool operator ==(global::Snippet.Meters a, global::Snippet.Meters b)
        => (a.Value == b.Value);

    public static bool operator !=(global::Snippet.Meters a, global::Snippet.Meters b)
        => (a.Value != b.Value);

    public static global::Snippet.Meters operator -(global::Snippet.Meters a)
        => new global::Snippet.Meters((-a.Value));
}
#pragma warning restore CS0660, CS0661

#pragma warning disable CS0660, CS0661
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Feet : global::Standard.IClonable<global::Snippet.Feet>
{
    public readonly double Value;

    public Feet(double value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    private Feet(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Feet __FromParts(double p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Feet(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public global::Snippet.Feet Clone()
        => new global::Snippet.Feet(Value);

    public static implicit operator double(global::Snippet.Feet value)
        => value.Value;

    public static explicit operator global::Snippet.Feet(double value)
        => new global::Snippet.Feet(value);

    public static global::Snippet.Feet operator +(global::Snippet.Feet a, global::Snippet.Feet b)
        => new global::Snippet.Feet((a.Value + b.Value));

    public static global::Snippet.Feet operator -(global::Snippet.Feet a, global::Snippet.Feet b)
        => new global::Snippet.Feet((a.Value - b.Value));

    public static global::Snippet.Feet operator *(global::Snippet.Feet a, global::Snippet.Feet b)
        => new global::Snippet.Feet((a.Value * b.Value));

    public static global::Snippet.Feet operator /(global::Snippet.Feet a, global::Snippet.Feet b)
        => new global::Snippet.Feet((a.Value / b.Value));

    public static global::Snippet.Feet operator %(global::Snippet.Feet a, global::Snippet.Feet b)
        => new global::Snippet.Feet((a.Value % b.Value));

    public static bool operator <(global::Snippet.Feet a, global::Snippet.Feet b)
        => (a.Value < b.Value);

    public static bool operator >(global::Snippet.Feet a, global::Snippet.Feet b)
        => (a.Value > b.Value);

    public static bool operator <=(global::Snippet.Feet a, global::Snippet.Feet b)
        => (a.Value <= b.Value);

    public static bool operator >=(global::Snippet.Feet a, global::Snippet.Feet b)
        => (a.Value >= b.Value);

    public static bool operator ==(global::Snippet.Feet a, global::Snippet.Feet b)
        => (a.Value == b.Value);

    public static bool operator !=(global::Snippet.Feet a, global::Snippet.Feet b)
        => (a.Value != b.Value);

    public static global::Snippet.Feet operator -(global::Snippet.Feet a)
        => new global::Snippet.Feet((-a.Value));
}
#pragma warning restore CS0660, CS0661

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Position position = new global::Snippet.Position(1, 2);
        global::Snippet.Point point = position;
        point.X = 99;
        global::Snippet.Position entered = ((global::Snippet.Position)(point));
        global::Snippet.Position moved = entered.Moved(5);
        global::Snippet.Money money = new global::Snippet.Cash(7);
        global::Snippet.Cash cash = ((global::Snippet.Cash)(money));
        global::Snippet.Feet feet = ((global::Snippet.Feet)(3.5));
        global::Snippet.Meters meters = ((global::Snippet.Meters)((double)(feet)));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"position.X={position.X} point.X={point.X} moved.X={moved.X}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"money={money.Amount} cash={cash.Amount} meters={meters}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

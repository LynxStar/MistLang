#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Position position = new Position(1, 2);
        Point point = ((Point)position);
        point.X = 99;
        Position entered = ((Position)point);
        Position moved = entered.Moved(5);
        Money money = ((Money)new Cash(7));
        Cash cash = ((Cash)money);
        Feet feet = ((Feet)3.5D);
        Meters meters = ((Meters)((double)feet));
        string t6 = MistText.Format(position.X);
        string t8 = MistText.Format(point.X);
        string t10 = MistText.Format(moved.X);
        Console.WriteLine(((((("position.X=" + t6) + " point.X=") + t8) + " moved.X=") + t10));
        string t17 = MistText.Format(money.__storage_Amount);
        string t19 = MistText.Format(cash.__storage_Amount);
        string t21 = MistText.Format(((double)meters));
        Console.WriteLine(((((("money=" + t17) + " cash=") + t19) + " meters=") + t21));
    }
}

#nullable enable annotations
namespace Snippet;
public class Money
{
    internal int __storage_Amount;
    public Money(int amount)
    {
        this.__storage_Amount = amount;
    }
    public int Amount
    {
        get
        {
            return this.__storage_Amount;
        }
    }
    internal Money(System.ValueTuple arg0, int arg1)
    {
        this.__storage_Amount = arg1;
    }
}

#nullable enable annotations
namespace Snippet;
internal class Cash
{
    internal int __storage_Amount;
    public Cash(int amount)
    {
        this.__storage_Amount = amount;
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator Money?(Cash? value)
    {
        if ((value is null))
        {
            return default(Money);
        }
        return new Money(default(System.ValueTuple), value.__storage_Amount);
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Cash?(Money? value)
    {
        if ((value is null))
        {
            return default(Cash);
        }
        return new Cash(default(System.ValueTuple), value.__storage_Amount);
    }
    public int Amount
    {
        get
        {
            return this.__storage_Amount;
        }
    }
    internal Cash(System.ValueTuple arg0, int arg1)
    {
        this.__storage_Amount = arg1;
    }
}

#nullable enable annotations
namespace Snippet;
internal readonly struct Meters
{
    public readonly double Value;
    public static implicit operator double(Meters value)
    {
        return value.Value;
    }
    public static explicit operator Meters(double value)
    {
        return new Meters(value);
    }
    internal Meters(double value)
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
internal readonly struct Feet
{
    public readonly double Value;
    public static implicit operator double(Feet value)
    {
        return value.Value;
    }
    public static explicit operator Feet(double value)
    {
        return new Feet(value);
    }
    internal Feet(double value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}

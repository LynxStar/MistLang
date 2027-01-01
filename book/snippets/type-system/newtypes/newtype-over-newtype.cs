#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Coins coins = new Coins(5);
        Cash cash = ((Cash)coins);
        Money money = ((Money)((Cash)coins));
        Coins fromCash = ((Coins)cash);
        Coins fromMoney = ((Coins)((Cash)money));
        Age t6 = ((Age)30);
        Years years = ((Years)t6);
        Age age = ((Age)years);
        int raw = ((int)((Age)years));
        string t10 = MistText.Format(cash.__storage_Amount);
        string t12 = MistText.Format(money.__storage_Amount);
        string t14 = MistText.Format(fromCash.__storage_Amount);
        string t16 = MistText.Format(fromMoney.__storage_Amount);
        Console.WriteLine(((((((("cash=" + t10) + " money=") + t12) + " fromCash=") + t14) + " fromMoney=") + t16));
        string t26 = MistText.Format(((int)((Age)years)));
        string t28 = MistText.Format(((int)age));
        string t29 = MistText.Format(raw);
        Console.WriteLine(((((("years=" + t26) + " age=") + t28) + " raw=") + t29));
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
internal class Coins
{
    internal int __storage_Amount;
    public Coins(int amount)
    {
        this.__storage_Amount = amount;
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator Cash?(Coins? value)
    {
        if ((value is null))
        {
            return default(Cash);
        }
        return new Cash(default(System.ValueTuple), value.__storage_Amount);
    }
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Coins?(Cash? value)
    {
        if ((value is null))
        {
            return default(Coins);
        }
        return new Coins(default(System.ValueTuple), value.__storage_Amount);
    }
    public int Amount
    {
        get
        {
            return this.__storage_Amount;
        }
    }
    internal Coins(System.ValueTuple arg0, int arg1)
    {
        this.__storage_Amount = arg1;
    }
}

#nullable enable annotations
namespace Snippet;
internal readonly struct Age
{
    public readonly int Value;
    public static implicit operator int(Age value)
    {
        return value.Value;
    }
    public static explicit operator Age(int value)
    {
        return new Age(value);
    }
    internal Age(int value)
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
internal readonly struct Years
{
    public readonly int Value;
    public static implicit operator Age(Years value)
    {
        return new Age(value.Value);
    }
    public static explicit operator Years(Age value)
    {
        return new Years(value.Value);
    }
    internal Years(int value)
    {
        this.Value = value;
    }
    public override string ToString()
    {
        return MistText.Format(this.Value);
    }
}

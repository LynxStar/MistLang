using Standard;

namespace Snippet;

public interface IPriced
{
    int Price();
}

public class Money : IPriced
{
    public Money(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }

    public int ReadAmount()
    {
        return Amount;
    }

    int IPriced.Price() => this.ReadAmount();

    protected int __conformanceλ536e69707065742e4d6f6e6579_0_0() => this.ReadAmount();
}

internal class Cash
{
    public Cash(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }

    public int ReadAmount()
    {
        return Amount;
    }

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

public class Program
{
    public static int Total(IPriced first, IPriced second)
    {
        return first.Price() + second.Price();
    }

    public static void Main(string[] args)
    {
        Cash cash = new Cash(7);
        IPriced priced = ((Money)(cash));
        object held = priced;
        System.Console.WriteLine(System.FormattableString.Invariant($"price={priced.Price()} total={Total(((Money)(cash)), new Money(3))}"));
        System.Console.WriteLine($"held is Money: {held is Money}, held is Cash: {held is Cash}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

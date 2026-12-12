using global::Standard;

namespace Snippet;

public interface IPriced
{
    int Price();
}

public class Money : global::Snippet.IPriced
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

    int global::Snippet.IPriced.Price() => this.ReadAmount();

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

public class Program
{
    public static int Total(global::Snippet.IPriced first, global::Snippet.IPriced second)
    {
        return first.Price() + second.Price();
    }

    public static void Main(string[] args)
    {
        global::Snippet.Cash cash = new global::Snippet.Cash(7);
        global::Snippet.IPriced priced = ((global::Snippet.Money)(cash));
        object held = priced;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"price={priced.Price()} total={(Total(((global::Snippet.Money)(cash)), new global::Snippet.Money(3)))}"));
        global::System.Console.WriteLine($"held is Money: {(held is global::Snippet.Money)}, held is Cash: {(held is global::Snippet.Cash)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

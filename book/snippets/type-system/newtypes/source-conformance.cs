#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static int Total(IPriced first, IPriced second)
    {
        return (first.Price() + second.Price());
    }
    public static void Main(string[] args)
    {
        Cash cash = new Cash(7);
        IPriced priced = ((IPriced)((Money)cash));
        object held = ((object)priced);
        string t5 = MistText.Format(priced.Price());
        string t12 = MistText.Format(Program.Total(((IPriced)((Money)cash)), ((IPriced)new Money(3))));
        Console.WriteLine(((("price=" + t5) + " total=") + t12));
        string t18 = MistText.Format((((object)held) is Money));
        string t21 = MistText.Format((((object)held) is Cash));
        Console.WriteLine(((("held is Money: " + t18) + ", held is Cash: ") + t21));
    }
}

#nullable enable annotations
namespace Snippet;
public interface IPriced
{
    public int Price();
}

#nullable enable annotations
namespace Snippet;
public class Money : IPriced
{
    internal int __storage_Amount;
    public Money(int amount)
    {
        this.__storage_Amount = amount;
    }
    public int ReadAmount()
    {
        return this.__storage_Amount;
    }
    public int Amount
    {
        get
        {
            return this.__storage_Amount;
        }
    }
    int IPriced.Price()
    {
        return this.ReadAmount();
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
    public int ReadAmount()
    {
        return this.__storage_Amount;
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

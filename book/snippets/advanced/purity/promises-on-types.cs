#nullable enable annotations
using Console = System.Console;
namespace PurityTypes;
public class Program
{
    public static int Counted(int a, int b)
    {
        Tally tally = new Tally(10);
        tally.Add(a);
        tally.Add(b);
        return tally.Total;
    }
    public static int Combined(Money a, Money b)
    {
        return a.Plus(b).Cents;
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("Counted(3, 4)=" + MistText.Format(Program.Counted(3, 4))));
        Money price = new Money(250);
        Money tax = new Money(20);
        Console.WriteLine(("Combined(price, tax)=" + MistText.Format(Program.Combined(price, tax))));
    }
}

#nullable enable annotations
namespace PurityTypes;
public class Tally
{
    private int total;
    public Tally(int start)
    {
        this.total = start;
    }
    public void Add(int n)
    {
        int t3 = (this.total + n);
        this.total = t3;
    }
    public int Total
    {
        get
        {
            return this.total;
        }
    }
}

#nullable enable annotations
namespace PurityTypes;
public class Money
{
    public readonly int Cents;
    public Money(int cents)
    {
        this.Cents = cents;
    }
    public Money Plus(Money other)
    {
        return new Money((this.Cents + other.Cents));
    }
}

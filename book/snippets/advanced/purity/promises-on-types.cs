using Standard;

namespace PurityTypes;

public class Tally
{
    private int total;

    public Tally(int start)
    {
        this.total = default(int);
        this.total = start;
    }

    public int Total
    {
        get
        {
            return this.total;
        }
    }

    public void Add(int n)
    {
        this.total = this.total + n;
    }
}

public class Money
{
    public readonly int Cents;

    public Money(int cents)
    {
        this.Cents = default(int);
        this.Cents = cents;
    }

    public Money Plus(Money other)
    {
        return new Money(this.Cents + other.Cents);
    }
}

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
        System.Console.WriteLine(System.FormattableString.Invariant($"Counted(3, 4)={Counted(3, 4)}"));
        Money price = new Money(250);
        Money tax = new Money(20);
        System.Console.WriteLine(System.FormattableString.Invariant($"Combined(price, tax)={Combined(price, tax)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

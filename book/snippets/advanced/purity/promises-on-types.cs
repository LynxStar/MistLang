using global::Standard;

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

    public global::PurityTypes.Money Plus(global::PurityTypes.Money other)
    {
        return new global::PurityTypes.Money(this.Cents + other.Cents);
    }
}

public class Program
{
    public static int Counted(int a, int b)
    {
        global::PurityTypes.Tally tally = new global::PurityTypes.Tally(10);
        tally.Add(a);
        tally.Add(b);
        return tally.Total;
    }

    public static int Combined(global::PurityTypes.Money a, global::PurityTypes.Money b)
    {
        return a.Plus(b).Cents;
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Counted(3, 4)={Counted(3, 4)}"));
        global::PurityTypes.Money price = new global::PurityTypes.Money(250);
        global::PurityTypes.Money tax = new global::PurityTypes.Money(20);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Combined(price, tax)={Combined(price, tax)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

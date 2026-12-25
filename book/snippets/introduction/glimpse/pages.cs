using Standard;

namespace Printing;

public class Page : IClonable<Page>
{
    public int Number;

    public Page(int n)
    {
        this.Number = default(int);
        this.Number = n;
    }

    public Page Clone()
    {
        var copy = (Page)MemberwiseClone();
        return copy;
    }
}

public class Printer
{
    private Page? pending;

    public Printer(Page first)
    {
        this.pending = null;
        this.pending = first;
    }

    public void Swap(ref Page? other)
    {
        MistExchange.Swap(ref this.pending, ref other);
    }

    public Page? Replace(Page next)
    {
        return MistExchange.Replace<Page?>(next, ref this.pending);
    }

    public Page? Take()
    {
        Page? page = MistExchange.Replace<Page?>(null, ref this.pending);
        return page;
    }
}

public class Program
{
    public static void Edit(Page page)
    {
        page.Number = 8;
    }

    public static void Inspect(Page page)
    {
        System.Console.WriteLine(page.Number.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void Print(Page page)
    {
        System.Console.WriteLine(page.Number.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void Main()
    {
        Page page = new Page(7);
        Edit(page);
        Inspect(page);
        Print(page);
        Printer printer = new Printer(new Page(1));
        Page? old = printer.Replace(new Page(2));
        {
            if (old is Page first)
            {
                Print(first.Clone());
            }
        }
        Page? spare = new Page(3);
        printer.Swap(ref spare);
        Page? current = printer.Take();
        {
            if (current is Page last)
            {
                Print(last.Clone());
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Printing;
public class Program
{
    public static void Edit(Page page)
    {
        page.Number = 8;
    }
    public static void Inspect(Page page)
    {
        Console.WriteLine(MistText.Format(((object)page.Number)));
    }
    public static void Print(Page page)
    {
        Console.WriteLine(MistText.Format(((object)page.Number)));
    }
    public static void Main()
    {
        Page page = new Page(7);
        Program.Edit(page);
        Program.Inspect(page);
        Program.Print(page.Clone());
        Printer printer = new Printer(new Page(1));
        Page old = printer.Replace(new Page(2));
        Page first = default(Page);
        {
            Page t8 = old;
            bool t9 = (t8 is not null);
            if (t9)
            {
                first = t8;
                Program.Print(first.Clone());
            }
        }
        Page spare = new Page(3);
        printer.Swap(ref spare);
        Page current = printer.Take();
        Page last = default(Page);
        {
            Page t16 = current;
            bool t17 = (t16 is not null);
            if (t17)
            {
                last = t16;
                Program.Print(last.Clone());
            }
        }
    }
}

#nullable enable annotations
namespace Printing;
public class Page
{
    public int Number;
    public Page(int n)
    {
        this.Number = n;
    }
    public virtual Page Clone()
    {
        return ((Page)this.MemberwiseClone());
    }
}

#nullable enable annotations
namespace Printing;
public class Printer
{
    private Page? pending;
    public Printer(Page first)
    {
        this.pending = first;
    }
    public void Swap(ref Page? other)
    {
        Page t1 = this.pending;
        this.pending = other;
        other = t1;
    }
    public Page? Replace(Page next)
    {
        Page t1 = next;
        Page t2 = this.pending;
        this.pending = t1;
        return t2;
    }
    public Page? Take()
    {
        Page t1 = default(Page);
        Page t2 = this.pending;
        this.pending = t1;
        Page page = t2;
        return page;
    }
}

using Standard;

namespace QueueExample;

public class Page
{
    public int Number;

    public Page(int number)
    {
        this.Number = default(int);
        this.Number = number;
    }
}

public class PrintQueue
{
    private Page? front;
    private Page? back;

    public PrintQueue(Page first, Page second)
    {
        this.front = null;
        this.back = null;
        this.front = first;
        this.back = second;
    }

    public void Swap()
    {
        MistExchange.Swap(ref this.front, ref this.back);
    }

    public Page? TakeFront()
    {
        Page? next = MistExchange.Replace<Page?>(null, ref this.front);
        return next;
    }

    public Page? ReplaceBack(Page replacement)
    {
        return MistExchange.Replace<Page?>(replacement, ref this.back);
    }
}

public class Program
{
    public static void Renumber(Page page, int number)
    {
        page.Number = number;
    }

    public static void StartOver(ref Page page)
    {
        page = new Page(1);
    }

    public static void Print(Page? item)
    {
        {
            if (item is Page page)
            {
                System.Console.WriteLine(System.FormattableString.Invariant($"Page {page.Number}"));
            }
            else
            {
                System.Console.WriteLine("Empty");
            }
        }
    }

    public static void Main()
    {
        Page page = new Page(7);
        Renumber(page, 8);
        System.Console.WriteLine(System.FormattableString.Invariant($"Edited: {page.Number}"));
        StartOver(ref page);
        System.Console.WriteLine(System.FormattableString.Invariant($"Replaced: {page.Number}"));
        PrintQueue queue = new PrintQueue(page, new Page(2));
        queue.Swap();
        Print(queue.TakeFront());
        Print(queue.TakeFront());
        Print(queue.ReplaceBack(new Page(3)));
        queue.Swap();
        Print(queue.TakeFront());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

#nullable enable annotations
using Console = System.Console;
namespace QueueExample;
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
        Page page = default(Page);
        {
            Page t1 = item;
            bool t2 = (t1 is not null);
            if (t2)
            {
                page = t1;
                Console.WriteLine(("Page " + MistText.Format(page.Number)));
            }
            else
            {
                Console.WriteLine("Empty");
            }
        }
    }
    public static void Main()
    {
        Page page = new Page(7);
        Program.Renumber(page, 8);
        Console.WriteLine(("Edited: " + MistText.Format(page.Number)));
        Program.StartOver(ref page);
        Console.WriteLine(("Replaced: " + MistText.Format(page.Number)));
        PrintQueue queue = new PrintQueue(page, new Page(2));
        queue.Swap();
        Program.Print(queue.TakeFront());
        Program.Print(queue.TakeFront());
        Program.Print(queue.ReplaceBack(new Page(3)));
        queue.Swap();
        Program.Print(queue.TakeFront());
    }
}

#nullable enable annotations
namespace QueueExample;
public class Page
{
    public int Number;
    public Page(int number)
    {
        this.Number = number;
    }
}

#nullable enable annotations
namespace QueueExample;
public class PrintQueue
{
    private Page? front;
    private Page? back;
    public PrintQueue(Page first, Page second)
    {
        this.front = first;
        this.back = second;
    }
    public void Swap()
    {
        Page t1 = this.front;
        Page t2 = this.back;
        this.front = t2;
        this.back = t1;
    }
    public Page? TakeFront()
    {
        Page t1 = default(Page);
        Page t2 = this.front;
        this.front = t1;
        Page next = t2;
        return next;
    }
    public Page? ReplaceBack(Page replacement)
    {
        Page t1 = replacement;
        Page t2 = this.back;
        this.back = t1;
        return t2;
    }
}

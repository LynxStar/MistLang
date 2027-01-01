#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int total = 100;
        total = (total - 10);
        total = (total * 2);
        total = (total / 4);
        total = (total % 7);
        Console.WriteLine(("total is " + MistText.Format(total)));
        string text = "a";
        text = (text + "b");
        text = (text + MistText.Format(3));
        Console.WriteLine(("text is " + text));
        Counter counter = new Counter();
        Counter t18 = counter;
        int t20 = (t18.Total + 7);
        t18.Total = t20;
        Counter t21 = counter;
        int t23 = (t21.Total * 2);
        t21.Total = t23;
        Console.WriteLine(("Total is " + MistText.Format(counter.Total)));
    }
}

#nullable enable annotations
namespace Snippet;
public class Counter
{
    public int Total { get; set; }
}

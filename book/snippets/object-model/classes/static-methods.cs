#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Counter
{
    private static int totalCreated;
    public Counter()
    {
        Snippet.Counter.totalCreated = (Snippet.Counter.totalCreated + 1);
    }
    public static int GetTotalCreated()
    {
        return Snippet.Counter.totalCreated;
    }
    public static void Main(string[] args)
    {
        Counter c1 = new Counter();
        Counter c2 = new Counter();
        Console.WriteLine(("Total: " + MistText.Format(Snippet.Counter.GetTotalCreated())));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Counter
{
    private static int totalCreated;
    private string name;
    public Counter(string name)
    {
        this.name = name;
        Snippet.Counter.totalCreated = (Snippet.Counter.totalCreated + 1);
    }
    public static int GetTotalCreated()
    {
        return Snippet.Counter.totalCreated;
    }
    public static void Main(string[] args)
    {
        Counter a = new Counter("Alpha");
        Counter b = new Counter("Beta");
        Console.WriteLine(("Total created: " + MistText.Format(Snippet.Counter.GetTotalCreated())));
    }
}

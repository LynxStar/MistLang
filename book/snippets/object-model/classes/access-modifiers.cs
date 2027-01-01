#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Counter
{
    private static int totalCreated;
    private string name;
    private int value;
    public Counter(string name)
    {
        this.name = name;
        this.value = 0;
        Snippet.Counter.totalCreated = (Snippet.Counter.totalCreated + 1);
    }
    public void Increment()
    {
        int t2 = (this.value + 1);
        this.value = t2;
    }
    public string Describe()
    {
        string t1 = this.name;
        string t3 = MistText.Format(this.value);
        return ((("Counter '" + t1) + "' = ") + t3);
    }
    public static void Main(string[] args)
    {
        Counter c = new Counter("Alpha");
        c.Increment();
        c.Increment();
        Console.WriteLine(c.Describe());
    }
}

using global::Standard;

namespace Snippet;

public class Counter
{
    private static int totalCreated;
    private string name;
    private int value;

    public Counter(string name)
    {
        this.name = "";
        this.value = default(int);
        this.name = name;
        this.value = 0;
        Counter.totalCreated = Counter.totalCreated + 1;
    }

    public void Increment()
    {
        this.value = this.value + 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Counter '{this.name}' = {this.value}");
    }

    public static void Main(string[] args)
    {
        global::Snippet.Counter c = new global::Snippet.Counter("Alpha");
        c.Increment();
        c.Increment();
        global::System.Console.WriteLine(c.Describe());
    }
}

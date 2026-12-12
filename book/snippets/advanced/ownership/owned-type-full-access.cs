using global::Standard;

namespace Snippet;

public class Accumulator
{
    private int Total;

    public Accumulator(int seed)
    {
        this.Total = default(int);
        this.Total = seed;
    }

    public void Add(int amount)
    {
        this.Total = this.Total + amount;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Accumulator(Total={this.Total})");
    }
}

public class OwnedTypeFullAccessDemo
{
    public static void Main()
    {
        global::Snippet.Accumulator a = new global::Snippet.Accumulator(100);
        a.Add(5);
        a.Add(20);
        global::System.Console.WriteLine($"owned type={a.Describe()}");
    }

    public OwnedTypeFullAccessDemo()
    {
    }

    public static OwnedTypeFullAccessDemo __CreateDefault()
    {
        return new OwnedTypeFullAccessDemo();
    }
}

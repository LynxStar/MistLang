using global::Standard;

namespace Snippet;

public class Counter
{
    public int Value;

    public Counter(int value)
    {
        this.Value = default(int);
        this.Value = value;
    }

    public void Increment()
    {
        this.Value = this.Value + 1;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Counter({this.Value})");
    }
}

public class SharedReferenceDemo
{
    public static void Main()
    {
        global::Snippet.Counter c1 = new global::Snippet.Counter(10);
        global::Snippet.Counter c2 = c1;
        c2.Increment();
        global::System.Console.WriteLine($"c1={c1.Describe()}, c2={c2.Describe()}");
    }

    public SharedReferenceDemo()
    {
    }

    public static SharedReferenceDemo __CreateDefault()
    {
        return new SharedReferenceDemo();
    }
}

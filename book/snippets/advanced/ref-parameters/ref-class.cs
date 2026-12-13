using global::Standard;

namespace Snippet;

public class Container
{
    public int Value;

    public Container(int value)
    {
        this.Value = default(int);
        this.Value = value;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Container({this.Value})");
    }
}

public class Program
{
    private static void ReplaceContainer(ref global::Snippet.Container c)
    {
        c = new global::Snippet.Container(999);
    }

    public static void Main()
    {
        global::Snippet.Container box = new global::Snippet.Container(42);
        global::System.Console.WriteLine($"before: {box.Describe()}");
        ReplaceContainer(ref box);
        global::System.Console.WriteLine($"after: {box.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

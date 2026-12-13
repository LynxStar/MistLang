using global::Standard;

namespace Snippet;

public class Pair
{
    public int X;
    public int Y;

    public Pair()
    {
        this.X = default(int);
        this.Y = default(int);
    }

    public static Pair __CreateDefault()
    {
        return new Pair();
    }
}

public class Factory
{
    public static T Create<T>(global::System.Func<T> __default_T)
    {
        return __default_T();
    }

    public Factory()
    {
    }

    public static Factory __CreateDefault()
    {
        return new Factory();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Pair p = global::Snippet.Factory.Create<global::Snippet.Pair>(() => global::Snippet.Pair.__CreateDefault());
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"X={p.X} Y={p.Y}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

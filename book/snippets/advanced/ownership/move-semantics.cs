using global::Standard;

namespace Snippet;

public class Handle
{
    public int Id;

    public Handle(int id)
    {
        this.Id = default(int);
        this.Id = id;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"Handle({this.Id})");
    }
}

public class MoveDemo
{
    public static void Consume(global::Snippet.Handle h)
    {
        global::System.Console.WriteLine($"consumed={h.Describe()}");
    }

    public static void Main()
    {
        global::Snippet.Handle h1 = new global::Snippet.Handle(10);
        global::System.Console.WriteLine($"before move={h1.Describe()}");
        global::Snippet.Handle h2 = h1;
        global::System.Console.WriteLine($"after move to h2={h2.Describe()}");
        Consume(h2);
        global::System.Console.WriteLine($"transfer complete");
    }

    public MoveDemo()
    {
    }

    public static MoveDemo __CreateDefault()
    {
        return new MoveDemo();
    }
}

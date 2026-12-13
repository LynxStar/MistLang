using global::Standard;

namespace Snippet;

public class Counter
{
    private static int totalCreated;
    private string name;

    public Counter(string name)
    {
        this.name = "";
        this.name = name;
        Counter.totalCreated = Counter.totalCreated + 1;
    }

    public static int GetTotalCreated()
    {
        return Counter.totalCreated;
    }

    public static void Main(string[] args)
    {
        global::Snippet.Counter a = new global::Snippet.Counter("Alpha");
        global::Snippet.Counter b = new global::Snippet.Counter("Beta");
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Total created: {(global::Snippet.Counter.GetTotalCreated())}"));
    }
}

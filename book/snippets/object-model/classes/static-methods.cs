using global::Standard;

namespace Snippet;

public class Counter
{
    private static int totalCreated;

    public Counter()
    {
        Counter.totalCreated = Counter.totalCreated + 1;
    }

    public static int GetTotalCreated()
    {
        return Counter.totalCreated;
    }

    public static void Main(string[] args)
    {
        global::Snippet.Counter c1 = new global::Snippet.Counter();
        global::Snippet.Counter c2 = new global::Snippet.Counter();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Total: {(global::Snippet.Counter.GetTotalCreated())}"));
    }
}

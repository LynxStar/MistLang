using Standard;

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
        Counter c1 = new Counter();
        Counter c2 = new Counter();
        System.Console.WriteLine(System.FormattableString.Invariant($"Total: {Counter.GetTotalCreated()}"));
    }
}

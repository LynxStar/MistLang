using Standard;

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
        Counter a = new Counter("Alpha");
        Counter b = new Counter("Beta");
        System.Console.WriteLine(System.FormattableString.Invariant($"Total created: {Counter.GetTotalCreated()}"));
    }
}

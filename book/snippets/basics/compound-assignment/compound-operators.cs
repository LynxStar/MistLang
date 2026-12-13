using global::Standard;

namespace Snippet;

public class Counter
{
    public int Total { get; set; }

    public Counter()
    {
        this.Total = default(int);
    }

    public static Counter __CreateDefault()
    {
        return new Counter();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        int total = 100;
        total -= 10;
        total *= 2;
        total /= 4;
        total %= 7;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"total is {total}"));
        string text = "a";
        text += "b";
        text += 3.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
        global::System.Console.WriteLine($"text is {text}");
        global::Snippet.Counter counter = new global::Snippet.Counter();
        counter.Total += 7;
        counter.Total *= 2;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Total is {counter.Total}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

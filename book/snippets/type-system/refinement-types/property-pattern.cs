using global::Standard;

namespace Snippet;

public class Interval
{
    public readonly int Start;
    public readonly int End;

    public Interval(int start, int end)
    {
        this.Start = default(int);
        this.End = default(int);
        this.Start = start;
        this.End = end;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Interval r = new global::Snippet.Interval(10, 50);
        {
            if (r is global::Snippet.Interval and { Start: >= 0 } and var valid)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Valid: Start={valid.Start}"));
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

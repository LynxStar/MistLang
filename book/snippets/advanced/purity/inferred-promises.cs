using global::Standard;

namespace PurityInference;

public class Vec
{
    public int X;

    public Vec(int x)
    {
        this.X = default(int);
        this.X = x;
    }
}

public class Holder
{
    public global::PurityInference.Vec Origin = new global::PurityInference.Vec(7);

    public Holder()
    {
    }

    public static Holder __CreateDefault()
    {
        return new Holder();
    }
}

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

    public int Length
    {
        get
        {
            return this.End - this.Start;
        }
    }
}

public class Program
{
    public static int Square(int n)
    {
        return n * n;
    }

    public static int SumOfSquares(int a, int b)
    {
        return Square(a) + Square(b);
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"SumOfSquares(3, 4)={SumOfSquares(3, 4)}"));
        global::PurityInference.Holder first = global::PurityInference.Holder.__CreateDefault();
        global::PurityInference.Holder second = global::PurityInference.Holder.__CreateDefault();
        first.Origin.X = 70;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"first.Origin.X={first.Origin.X} second.Origin.X={second.Origin.X}"));
        global::PurityInference.Interval span = new global::PurityInference.Interval(3, 8);
        {
            if (span is global::PurityInference.Interval and { Length: > 0 } and var proven)
            {
                global::System.Console.WriteLine(global::System.FormattableString.Invariant($"proven.Length={proven.Length}"));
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

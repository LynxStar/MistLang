#nullable enable annotations
using Console = System.Console;
namespace PurityInference;
public class Program
{
    public static int Square(int n)
    {
        return (n * n);
    }
    public static int SumOfSquares(int a, int b)
    {
        return (Program.Square(a) + Program.Square(b));
    }
    public static void Main(string[] args)
    {
        Console.WriteLine(("SumOfSquares(3, 4)=" + MistText.Format(Program.SumOfSquares(3, 4))));
        Holder first = new Holder();
        Holder second = new Holder();
        first.Origin.X = 70;
        string t7 = MistText.Format(first.Origin.X);
        string t10 = MistText.Format(second.Origin.X);
        Console.WriteLine(((("first.Origin.X=" + t7) + " second.Origin.X=") + t10));
        Interval span = new Interval(3, 8);
        Interval proven = default(Interval);
        {
            Interval t14 = span;
            bool t17;
            if ((t14.Length > 0))
            {
                proven = t14;
                t17 = true;
            }
            else
            {
                t17 = false;
            }
            if (t17)
            {
                Console.WriteLine(("proven.Length=" + MistText.Format(proven.Length)));
            }
        }
    }
}

#nullable enable annotations
namespace PurityInference;
public class Vec
{
    public int X;
    public Vec(int x)
    {
        this.X = x;
    }
}

#nullable enable annotations
namespace PurityInference;
public class Holder
{
    public Vec Origin = Holder.Initialize_Origin();
    internal static Vec Initialize_Origin()
    {
        return new Vec(7);
    }
}

#nullable enable annotations
namespace PurityInference;
public class Interval
{
    public readonly int Start;
    public readonly int End;
    public Interval(int start, int end)
    {
        this.Start = start;
        this.End = end;
    }
    public int Length
    {
        get
        {
            return (this.End - this.Start);
        }
    }
}

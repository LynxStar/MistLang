#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Interval r = new Interval(10, 50);
        Interval valid = default(Interval);
        {
            Interval t1 = r;
            bool t4;
            if ((t1.Start >= 0))
            {
                valid = t1;
                t4 = true;
            }
            else
            {
                t4 = false;
            }
            if (t4)
            {
                Console.WriteLine(("Valid: Start=" + MistText.Format(valid.Start)));
            }
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Interval
{
    public readonly int Start;
    public readonly int End;
    public Interval(int start, int end)
    {
        this.Start = start;
        this.End = end;
    }
}

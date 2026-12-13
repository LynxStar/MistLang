using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Func<int, bool> isEven = (int x) => x % 2 == 0;
        global::System.Func<int, string> toStr = (int x) => global::System.FormattableString.Invariant($"val={x}");
        global::System.Console.WriteLine($"isEven(4)={isEven(4)}");
        global::System.Console.WriteLine($"isEven(7)={isEven(7)}");
        global::System.Console.WriteLine($"toStr(99)={toStr(99)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

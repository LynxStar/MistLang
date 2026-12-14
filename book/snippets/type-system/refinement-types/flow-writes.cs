using global::Standard;

namespace Snippet;

public class Program
{
    public static int Replacement()
    {
        return 7;
    }

    public static void NeedsTen(int value)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Still ten: {value}"));
    }

    public static void Main(string[] args)
    {
        int x = 5;
        int y = x * 2;
        x = Replacement();
        NeedsTen(y);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"x is now {x}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

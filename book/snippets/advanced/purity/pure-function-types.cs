using global::Standard;

namespace PurityFunctions;

public class Program
{
    public static int Twice(global::System.Func<int, int> f, int x)
    {
        return f(f(x));
    }

    public static int AddTen(int n)
    {
        return n + 10;
    }

    public static void Main(string[] args)
    {
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Twice(n => n + 1, 3)={Twice((int n) => n + 1, 3)}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Twice(AddTen, 1)={Twice(AddTen, 1)}"));
        int offset = 100;
        global::System.Func<int, int> shift = (int n) => n + offset;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Twice(shift, 1)={Twice(shift, 1)}"));
        global::System.Func<int, int> plain = shift;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"plain(1)={plain(1)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

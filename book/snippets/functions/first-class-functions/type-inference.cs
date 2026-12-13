using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Func<int, int> doubler = (int x) => x * 2;
        global::System.Func<int, int> square = (int x) => x * x;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"doubler(5)={doubler(5)}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"square(4)={square(4)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

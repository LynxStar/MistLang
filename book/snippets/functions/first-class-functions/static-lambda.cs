using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Func<int, int, int> add = static (int a, int b) => a + b;
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"add(10,20)={add(10, 20)}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

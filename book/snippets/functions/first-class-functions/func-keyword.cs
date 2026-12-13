using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Func<int, int> doubler = (int x) => x * 2;
        global::System.Func<int, int, int> adder = (int x, int y) => x + y;
        global::System.Func<string> greeter = () => "Hello, Mist!";
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"doubler(5)={doubler(5)}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"adder(3,4)={adder(3, 4)}"));
        global::System.Console.WriteLine($"greeter()={greeter()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

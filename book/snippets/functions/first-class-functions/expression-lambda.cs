using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Func<int, int> square = (int x) => x * x;
        global::System.Func<int, int, int> multiply = (int x, int y) => x * y;
        global::System.Func<string> hello = () => "Hello!";
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"square(6)={square(6)}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"multiply(3,7)={multiply(3, 7)}"));
        global::System.Console.WriteLine($"hello()={hello()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

using global::Standard;
using global::System.Linq;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        int[] numbers = new int[] { 1, 2, 3, 4, 5 };
        int count = numbers.Count();
        int first = numbers.First();
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"Count: {count}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"First: {first}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

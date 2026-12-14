using global::Standard;
using global::System.Collections.Generic;

namespace Snippet;

public class Program
{
    public static bool IsPositive(int x)
    {
        return x > 0;
    }

    public static void Main(string[] args)
    {
        global::System.Collections.Generic.List<int> numbers = new global::System.Collections.Generic.List<int>();
        numbers.Add(-2);
        numbers.Add(-1);
        numbers.Add(0);
        numbers.Add(1);
        numbers.Add(2);
        numbers.Add(3);
        global::System.Collections.Generic.List<int> positives = numbers.FindAll((int x) => x > 0);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"positives={positives.Count}"));
        global::System.Collections.Generic.List<int> alsoPositives = numbers.FindAll(IsPositive);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"alsoPositives={alsoPositives.Count}"));
        global::System.Func<int, bool> isEven = (int x) => x % 2 == 0;
        global::System.Predicate<int> predicate = new global::System.Predicate<int>((isEven).Invoke);
        global::System.Collections.Generic.List<int> evens = numbers.FindAll(predicate);
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"evens={evens.Count}"));
        global::System.Func<int, bool> backToFunc = new global::System.Func<int, bool>((predicate).Invoke);
        global::System.Console.WriteLine($"backToFunc(4)={backToFunc(4)}");
        global::System.Console.WriteLine($"predicate(6)={predicate(6)}");
        global::System.Console.WriteLine($"predicate(7)={predicate(7)}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

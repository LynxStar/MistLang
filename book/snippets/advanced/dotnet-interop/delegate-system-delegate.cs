using global::Standard;
using global::System.Collections.Generic;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Func<int, bool> isPositive = (int x) => x > 0;
        global::System.Delegate baseDelegate = isPositive;
        global::System.Console.WriteLine($"delegateType={baseDelegate.GetType().Name}");
        global::System.Predicate<int> pred = new global::System.Predicate<int>((int x) => x < 10);
        global::System.Delegate fromNamed = pred;
        global::System.Console.WriteLine($"fromNamedType={fromNamed.GetType().Name}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

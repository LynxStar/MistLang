#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        System.Func<int, bool> isPositive = (int x) =>
        {
            return (x > 0);
        };
        System.Delegate baseDelegate = ((System.Delegate)isPositive);
        Console.WriteLine(("delegateType=" + baseDelegate.GetType().Name));
        System.Func<int, bool> t9 = (int x) =>
        {
            return (x < 10);
        };
        System.Predicate<int> pred = new System.Predicate<int>(t9);
        System.Delegate fromNamed = ((System.Delegate)pred);
        Console.WriteLine(("fromNamedType=" + fromNamed.GetType().Name));
    }
}

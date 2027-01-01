#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static bool IsPositive(int x)
    {
        return (x > 0);
    }
    public static void Main(string[] args)
    {
        System.Collections.Generic.List<int> numbers = new System.Collections.Generic.List<int>();
        System.Collections.Generic.List<int> t1 = numbers;
        int t2 = unchecked(-(2));
        t1.Add(t2);
        System.Collections.Generic.List<int> t3 = numbers;
        int t4 = unchecked(-(1));
        t3.Add(t4);
        numbers.Add(0);
        numbers.Add(1);
        numbers.Add(2);
        numbers.Add(3);
        System.Collections.Generic.List<int> t9 = numbers;
        System.Func<int, bool> t12 = (int x) =>
        {
            return (x > 0);
        };
        System.Collections.Generic.List<int> positives = t9.FindAll(new System.Predicate<int>(t12));
        Console.WriteLine(("positives=" + MistText.Format(positives.Count)));
        System.Collections.Generic.List<int> t17 = numbers;
        System.Predicate<int> t19 = (int x) =>
        {
            return Program.IsPositive(x);
        };
        System.Collections.Generic.List<int> alsoPositives = t17.FindAll(t19);
        Console.WriteLine(("alsoPositives=" + MistText.Format(alsoPositives.Count)));
        System.Func<int, bool> isEven = (int x) =>
        {
            return ((x % 2) == 0);
        };
        System.Predicate<int> predicate = new System.Predicate<int>(isEven);
        System.Collections.Generic.List<int> evens = numbers.FindAll(new System.Predicate<int>(predicate));
        Console.WriteLine(("evens=" + MistText.Format(evens.Count)));
        System.Func<int, bool> backToFunc = new System.Func<int, bool>(predicate);
        Console.WriteLine(("backToFunc(4)=" + MistText.Format(backToFunc(4))));
        Console.WriteLine(("predicate(6)=" + MistText.Format(predicate(6))));
        Console.WriteLine(("predicate(7)=" + MistText.Format(predicate(7))));
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main()
    {
        System.Func<int, bool> t4 = (int x) =>
        {
            return ((x % 2) == 0);
        };
        System.Predicate<int> isEven = new System.Predicate<int>(t4);
        bool result = isEven(4);
        Console.WriteLine(MistText.Format(((object)result)));
    }
}

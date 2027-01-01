#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        int counter = 0;
        System.Func<int> increment = () =>
        {
            counter = (counter + 1);
            return counter;
        };
        Console.WriteLine(("increment()=" + MistText.Format(increment())));
        Console.WriteLine(("increment()=" + MistText.Format(increment())));
        Console.WriteLine(("counter=" + MistText.Format(counter)));
    }
}

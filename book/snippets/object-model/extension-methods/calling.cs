#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        Greeting greeting = new Greeting("Hello beautiful world");
        int wc = GreetingExtensions_declaring_0.WordCount(greeting);
        string upper = GreetingExtensions_declaring_0.Uppercase(greeting);
        Greeting repeated = GreetingExtensions_withparams_0.Repeat(greeting, 2);
        Console.WriteLine(MistText.Format(((object)wc)));
        Console.WriteLine(upper);
    }
}

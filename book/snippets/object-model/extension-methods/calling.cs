using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        Greeting greeting = new Greeting("Hello beautiful world");
        int wc = GreetingExtensions_declaring_0.WordCount(greeting);
        string upper = GreetingExtensions_declaring_0.Uppercase(greeting);
        Greeting repeated = GreetingExtensions_withparams_0.Repeat(greeting, 2);
        System.Console.WriteLine(wc.ToString(System.Globalization.CultureInfo.InvariantCulture));
        System.Console.WriteLine(upper);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

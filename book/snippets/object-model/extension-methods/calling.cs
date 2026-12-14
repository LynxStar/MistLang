using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Greeting greeting = new global::Snippet.Greeting("Hello beautiful world");
        int wc = global::Snippet.GreetingExtensions_declaring_0.WordCount(greeting);
        string upper = global::Snippet.GreetingExtensions_declaring_0.Uppercase(greeting);
        global::Snippet.Greeting repeated = global::Snippet.GreetingExtensions_withparams_0.Repeat(greeting, 2);
        global::System.Console.WriteLine(wc.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        global::System.Console.WriteLine(upper);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

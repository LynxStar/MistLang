using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.FriendlyDog dog = new global::Snippet.FriendlyDog("Rex");
        global::Snippet.FormalCat cat = new global::Snippet.FormalCat("Whiskers");
        global::System.Console.WriteLine(dog.Greet());
        global::System.Console.WriteLine(cat.Greet());
        global::Snippet.IGreetable greeter = dog;
        global::System.Console.WriteLine(greeter.Greet());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

using Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        FriendlyDog dog = new FriendlyDog("Rex");
        FormalCat cat = new FormalCat("Whiskers");
        System.Console.WriteLine(dog.Greet());
        System.Console.WriteLine(cat.Greet());
        IGreetable greeter = dog;
        System.Console.WriteLine(greeter.Greet());
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

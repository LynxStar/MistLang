#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        FriendlyDog dog = new FriendlyDog("Rex");
        FormalCat cat = new FormalCat("Whiskers");
        Console.WriteLine(dog.Greet());
        Console.WriteLine(cat.Greet());
        IGreetable greeter = ((IGreetable)dog);
        Console.WriteLine(greeter.Greet());
    }
}

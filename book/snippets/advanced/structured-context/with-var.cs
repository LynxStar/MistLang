#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        string greeting = "hello";
        string t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = greeting;
        try
        {
            Console.WriteLine(greeting);
            string result = Greeter.GetGreeting();
            Console.WriteLine(result);
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}

#nullable enable annotations
namespace Snippet;
public class Greeter
{
    public static string GetGreeting()
    {
        string message = MistContext.slot0.Value;
        return message;
    }
}

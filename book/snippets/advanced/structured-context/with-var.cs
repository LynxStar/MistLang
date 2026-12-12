using global::Standard;

namespace Snippet;

public class Greeter
{
    public static string GetGreeting()
    {
        var message = (string)global::MistContext.Peek<string>();
        return message;
    }

    public Greeter()
    {
    }

    public static Greeter __CreateDefault()
    {
        return new Greeter();
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        {
            var greeting = "hello";
            global::MistContext.Push<string>(greeting);
            try
            {
                global::System.Console.WriteLine(greeting);
                string result = global::Snippet.Greeter.GetGreeting();
                global::System.Console.WriteLine(result);
            }
            finally
            {
                global::MistContext.Pop<string>();
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

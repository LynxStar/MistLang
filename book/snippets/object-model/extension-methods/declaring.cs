using global::Standard;

namespace Snippet;

public class Greeting
{
    public string Message;

    public Greeting(string message)
    {
        this.Message = "";
        this.Message = message;
    }
}

public static class GreetingExtensions_declaring_0
{
    public static int WordCount(this global::Snippet.Greeting self)
    {
        return self.Message.Length;
    }

    public static string Uppercase(this global::Snippet.Greeting self)
    {
        return self.Message;
    }
}

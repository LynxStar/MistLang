using global::Standard;

namespace Snippet;

public class Program
{
    public static void Main(string[] args)
    {
        global::System.Action<string> printer = (string msg) => global::System.Console.WriteLine($"[LOG] {msg}");
        global::System.Action doNothing = () =>
        {
        }
;
        printer("hello");
        doNothing();
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}

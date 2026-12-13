using global::Standard;

namespace Snippet;

public class Logger
{
    public static void Log(string msg)
    {
        var prefix = (string)global::MistContext.Peek<string>();
        global::System.Console.WriteLine($"[{prefix}] {msg}");
    }

    public Logger()
    {
    }

    public static Logger __CreateDefault()
    {
        return new Logger();
    }
}

public class ContextScopeDemo
{
    public static void Main(string[] args)
    {
        {
            var prefix = "OUTER";
            global::MistContext.Push<string>(prefix);
            try
            {
                global::Snippet.Logger.Log("message 1");
                {
                    {
                        var prefix_1 = "INNER";
                        global::MistContext.Push<string>(prefix_1);
                        try
                        {
                            global::Snippet.Logger.Log("message 2");
                        }
                        finally
                        {
                            global::MistContext.Pop<string>();
                        }
                    }
                }
                global::Snippet.Logger.Log("message 3");
            }
            finally
            {
                global::MistContext.Pop<string>();
            }
        }
    }

    public ContextScopeDemo()
    {
    }

    public static ContextScopeDemo __CreateDefault()
    {
        return new ContextScopeDemo();
    }
}

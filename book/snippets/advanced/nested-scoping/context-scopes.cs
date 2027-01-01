#nullable enable annotations
namespace Snippet;
public class ContextScopeDemo
{
    public static void Main(string[] args)
    {
        string prefix = "OUTER";
        string t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = prefix;
        try
        {
            Logger.Log("message 1");
            {
                string prefix_1 = "INNER";
                string t2 = MistContext.slot0.Value;
                MistContext.slot0.Value = prefix_1;
                try
                {
                    Logger.Log("message 2");
                }
                finally
                {
                    MistContext.slot0.Value = t2;
                }
            }
            Logger.Log("message 3");
        }
        finally
        {
            MistContext.slot0.Value = t1;
        }
    }
}

#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Logger
{
    public static void Log(string msg)
    {
        string prefix = MistContext.slot0.Value;
        string t2 = msg;
        Console.WriteLine(((("[" + prefix) + "] ") + t2));
    }
}

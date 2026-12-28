#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static void Main(string[] args)
    {
        string message = "propagated";
        string t1 = MistContext.slot0.Value;
        MistContext.slot0.Value = message;
        try
        {
            string result = Intermediary.Forward();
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
public class Consumer
{
    public static string GetMessage()
    {
        string msg = MistContext.slot0.Value;
        return msg;
    }
}

#nullable enable annotations
namespace Snippet;
public class Intermediary
{
    public static string Forward()
    {
        return Consumer.GetMessage();
    }
}

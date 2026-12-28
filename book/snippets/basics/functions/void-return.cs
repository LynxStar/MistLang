#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Logger
{
    public static void Log(string message)
    {
        Console.WriteLine(("[LOG] " + message));
    }
    public static void Main(string[] args)
    {
        Logger.Log("Application started");
        Logger.Log("Processing complete");
    }
}

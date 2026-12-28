#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class DataService
{
    private async System.Threading.Tasks.Task<int> FetchCount()
    {
        return 42;
    }
    private async System.Threading.Tasks.Task LogMessage(string message)
    {
        Console.WriteLine(message);
    }
    public static async System.Threading.Tasks.Task<string> GetName()
    {
        return "Mist";
    }
}

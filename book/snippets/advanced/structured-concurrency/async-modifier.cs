using global::Standard;

namespace Snippet;

public class DataService
{
    private async global::System.Threading.Tasks.Task<int> FetchCount()
    {
        return 42;
    }

    private async global::System.Threading.Tasks.Task LogMessage(string message)
    {
        global::System.Console.WriteLine(message);
    }

    public static async global::System.Threading.Tasks.Task<string> GetName()
    {
        return "Mist";
    }

    public DataService()
    {
    }

    public static DataService __CreateDefault()
    {
        return new DataService();
    }
}

using global::Standard;

namespace Snippet;

public class Program
{
    public static async global::System.Threading.Tasks.Task<int> Compute()
    {
        return 42;
    }

    public static async global::System.Threading.Tasks.Task<global::System.Threading.Tasks.Task<int>> GetTask()
    {
        return Compute();
    }

    public static async global::System.Threading.Tasks.Task Main()
    {
        global::System.Threading.Tasks.Task<int> task = await GetTask();
        try
        {
            global::System.Console.WriteLine((await task).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            await task;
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

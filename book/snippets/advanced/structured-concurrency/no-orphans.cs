using Standard;

namespace Snippet;

public class Program
{
    public static async System.Threading.Tasks.Task<int> Compute()
    {
        return 42;
    }

    public static async System.Threading.Tasks.Task<System.Threading.Tasks.Task<int>> GetTask()
    {
        return Compute();
    }

    public static async System.Threading.Tasks.Task Main()
    {
        System.Threading.Tasks.Task<int> task = await GetTask();
        try
        {
            System.Console.WriteLine((await task).ToString(System.Globalization.CultureInfo.InvariantCulture));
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

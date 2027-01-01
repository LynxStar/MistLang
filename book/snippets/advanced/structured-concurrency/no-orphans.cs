#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static async System.Threading.Tasks.Task<int> Compute()
    {
        return 42;
    }
    public static System.Threading.Tasks.Task<int> GetTask()
    {
        return Program.Compute();
    }
    public static async System.Threading.Tasks.Task Main()
    {
        System.Threading.Tasks.Task<int> task = Program.GetTask();
        try
        {
            int t1 = await task;
            Console.WriteLine(MistText.Format(((object)t1)));
        }
        finally
        {
            await task;
        }
    }
}

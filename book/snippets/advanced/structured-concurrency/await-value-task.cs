#nullable enable annotations
using Console = System.Console;
namespace Snippet;
public class Program
{
    public static async System.Threading.Tasks.Task Main()
    {
        System.Threading.Tasks.Task<int> task = System.Threading.Tasks.Task.Run(() =>
        {
            return 42;
        });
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

#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        async System.Threading.Tasks.Task<int> ExpensiveComputation()
        {
            Console.WriteLine("Computing...");
            return 42;
        }
        async System.Threading.Tasks.Task Main()
        {
            System.Threading.Tasks.Task<int> task = ExpensiveComputation();
            try
            {
                int t1 = await task;
                int first = t1;
                int t2 = await task;
                int second = t2;
                Console.WriteLine(MistText.Format(((object)(first == second))));
            }
            finally
            {
                await task;
            }
        }
        return 0;
    }
}

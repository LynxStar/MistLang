#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        async System.Threading.Tasks.Task<int> SlowCompute()
        {
            System.Threading.Tasks.Task.Yield();
            return 42;
        }
        async System.Threading.Tasks.Task Main()
        {
            System.Threading.Tasks.Task<int> task = SlowCompute();
            try
            {
                System.Threading.Tasks.Task.Yield();
                int t1 = await task;
                int result = t1;
                Console.WriteLine(MistText.Format(((object)result)));
            }
            finally
            {
                await task;
            }
        }
        return 0;
    }
}

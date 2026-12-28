#nullable enable annotations
using Console = System.Console;
public static class __MistEntry
{
    public static int Main(string[] args)
    {
        int ComputeSync()
        {
            int t1 = unchecked(2 + 2);
            return t1;
        }
        async System.Threading.Tasks.Task<int> ComputeAsync()
        {
            int t2 = unchecked(3 + 3);
            return t2;
        }
        async System.Threading.Tasks.Task<int> ComputePromoted()
        {
            int t4 = await ComputeAsync();
            return t4;
        }
        async System.Threading.Tasks.Task Main()
        {
            System.Threading.Tasks.Task<int> task1 = System.Threading.Tasks.Task.Run(() =>
            {
                return ComputeSync();
            });
            try
            {
                System.Threading.Tasks.Task<int> task2 = ComputeAsync();
                try
                {
                    int t7 = await ComputeAsync();
                    int value = t7;
                    System.Threading.Tasks.Task<int> promotedTask = System.Threading.Tasks.Task.Run(async () =>
                    {
                        int t8 = await ComputePromoted();
                        return t8;
                    });
                    try
                    {
                        int t9 = await promotedTask;
                        Console.WriteLine(MistText.Format(((object)t9)));
                    }
                    finally
                    {
                        await promotedTask;
                    }
                }
                finally
                {
                    await task2;
                }
            }
            finally
            {
                await task1;
            }
        }
        return 0;
    }
}

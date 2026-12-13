using global::Standard;

int ComputeSync()
{
    return 2 + 2;
}
async global::System.Threading.Tasks.Task<int> ComputeAsync()
{
    return 3 + 3;
}
async global::System.Threading.Tasks.Task<int> ComputePromoted()
{
    return await ComputeAsync();
}
async global::System.Threading.Tasks.Task Main()
{
    global::System.Threading.Tasks.Task<int> task1 = global::System.Threading.Tasks.Task.Run(() => ComputeSync());
    try
    {
        global::System.Threading.Tasks.Task<int> task2 = ComputeAsync();
        try
        {
            int value = await ComputeAsync();
            global::System.Threading.Tasks.Task<int> promotedTask = global::System.Threading.Tasks.Task.Run(async () => await ComputePromoted());
            try
            {
                global::System.Console.WriteLine((await promotedTask).ToString(global::System.Globalization.CultureInfo.InvariantCulture));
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

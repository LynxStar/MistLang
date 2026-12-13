using global::Standard;

async global::System.Threading.Tasks.Task<int> SlowCompute()
{
    var __e1 = global::System.Threading.Tasks.Task.Yield();
    try
    {
        return 42;
    }
    finally
    {
        await __e1;
    }
}
async global::System.Threading.Tasks.Task Main()
{
    global::System.Threading.Tasks.Task<int> task = SlowCompute();
    try
    {
        var __e2 = global::System.Threading.Tasks.Task.Yield();
        try
        {
            int result = await task;
            global::System.Console.WriteLine(result.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            await __e2;
        }
    }
    finally
    {
        await task;
    }
}

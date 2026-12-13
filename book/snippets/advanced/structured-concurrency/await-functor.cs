using global::Standard;

async global::System.Threading.Tasks.Task<int> ComputeValue()
{
    return 42;
}
async global::System.Threading.Tasks.Task Main()
{
    global::System.Threading.Tasks.Task<int> task = ComputeValue();
    try
    {
        int result = await task;
        global::System.Console.WriteLine(result.ToString(global::System.Globalization.CultureInfo.InvariantCulture));
    }
    finally
    {
        await task;
    }
}

using global::Standard;

async global::System.Threading.Tasks.Task<int> ExpensiveComputation()
{
    global::System.Console.WriteLine("Computing...");
    return 42;
}
async global::System.Threading.Tasks.Task Main()
{
    global::System.Threading.Tasks.Task<int> task = ExpensiveComputation();
    try
    {
        int first = await task;
        int second = await task;
        global::System.Console.WriteLine(first == second);
    }
    finally
    {
        await task;
    }
}

using global::Standard;

async global::System.Threading.Tasks.Task<string> FetchData()
{
    return "data";
}
async global::System.Threading.Tasks.Task SendNotification()
{
    global::System.Console.WriteLine("Notification sent");
}
async global::System.Threading.Tasks.Task ProcessAll()
{
    var __e1 = FetchData();
    try
    {
        var __e2 = SendNotification();
        try
        {
            global::System.Console.WriteLine("Processing...");
        }
        finally
        {
            await __e2;
        }
    }
    finally
    {
        await __e1;
    }
}
